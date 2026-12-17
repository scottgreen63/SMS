using System.Linq.Expressions;

using Microsoft.AspNetCore.Components;

using Radzen;
using Radzen.Blazor;

using SMS_Application.Interfaces;
using SMS_Application.Commands;
using SMS_Application.Queries;

using SMS_Domain.Entities;
using SMS_Domain.Events;
using SMS_Domain.Enums;
using SMS_Domain.Errors;
using SMS_Domain.ValueObjects;

using SMS_Shared.Configuration;

using SMS3.Components.Shared;
using SMS3.Components.Shared.UIHelpers;
using SMS3.Hubs.Contracts;

namespace SMS3.Components.Pages.SMSListings;

/// <summary>
/// Hazard Location Listing Component - Enhanced with full CRUD operations and advanced filtering
/// Provides comprehensive data grid listing with view details, edit navigation, and delete functionality
/// </summary>
public partial class HazardLocationListing : ComponentBase, IEventReceiver, IDisposable
{
    private string _basicTextStyle = "font-size:smaller;font-weight: 600";

    #region Dependencies
    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private ILogger<HazardLocationListing> _logger { get; set; } = default!;
    [Inject] private IBaseEventBus _eventBus { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;
 
    [Inject] private DialogService _dialogService { get; set; } = default!;
    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;
    [Inject] private ILiveUpdatesPublisher _liveUpdatesPublisher { get; set; } = default!;
    [Inject] private IRecordLockLeaseCoordinator _recordLockLeaseCoordinator { get; set; } = default!;
    [Inject] private IReportGraphLockService _reportGraphLockService { get; set; } = default!;
    #endregion

    #region Properties
    private RadzenDataGrid<HazardLocation>? _locationsGrid;
    private IEnumerable<HazardLocation> _locations = new List<HazardLocation>();
    private List<HazardLocation> _allLocations = new List<HazardLocation>(); // Store all locations for client-side filtering
    private readonly Dictionary<string, string> _hazardCodeToReportCodeMap = new(StringComparer.OrdinalIgnoreCase);
    private int _totalCount;
    private bool _isLoading = false;
    private readonly HashSet<string> _lockedRecordKeys = new(StringComparer.OrdinalIgnoreCase);
    private string _activeRecordLockKey = string.Empty;
    private string _activeReportCode = string.Empty;
    private bool _showLocationMapModal;
    private HazardLocation? _selectedMapLocation;
    private Hazard? _selectedMapHazard;
    private string _selectedMapTitle = string.Empty;
    private string _selectedMapSubtitle = string.Empty;
    #endregion
    
    #region Lifecycle Methods
    protected override async Task OnInitializedAsync()
    {
        EventBusDispatcher.Register(this, _currentUserService?.UserCode ?? string.Empty, BuildCurrentSessionKey());
        HydrateLockedRecordKeys();
        await LoadInitialData();
    }

    private void HydrateLockedRecordKeys()
    {
        _lockedRecordKeys.Clear();
        foreach (var lockKey in RecordLockStateStore.GetLockedKeys())
        {
            _lockedRecordKeys.Add(lockKey);
        }
    }

    public void Dispose()
    {
        EventBusDispatcher.Unregister(this);
        _reportGraphLockService.StopHeartbeat(BuildCurrentSessionKey());
        _ = InvokeAsync(() => ReleaseActiveRecordLockAsync("NavigationAway"));
    }

    public async Task HandleEventAsync(NotificationSeverity severity, string title, string message, int duration)
    {
        if (!title.Contains(LiveUpdateEventNames.RecordEditLocked, StringComparison.OrdinalIgnoreCase)
            && !title.Contains(LiveUpdateEventNames.RecordEditReleased, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var lockKey = LiveUpdateRecordLockMessage.TryExtractLockKey(message);
        if (!LiveUpdateRecordLock.TryGetReportCode(lockKey, out _))
        {
            return;
        }

        await InvokeAsync(async () =>
        {
            if (title.Contains(LiveUpdateEventNames.RecordEditLocked, StringComparison.OrdinalIgnoreCase))
            {
                _lockedRecordKeys.Add(lockKey!);
            }
            else
            {
                _lockedRecordKeys.Remove(lockKey!);
                await LoadInitialData();
                if (_locationsGrid is not null)
                {
                    await _locationsGrid.Reload();
                }
            }

            StateHasChanged();
        });
    }

    private string BuildCurrentSessionKey()
    {
        return $"hazard-location-listing:{_currentUserService?.UserCode}:{GetHashCode()}";
    }

    private bool IsRecordLocked(string? reportCode)
    {
        if (string.IsNullOrWhiteSpace(reportCode) || string.Equals(reportCode, "N/A", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var lockKey = LiveUpdateRecordLock.BuildKey(reportCode);
        var isStoreLocked = RecordLockStateStore.IsLockKeyLocked(lockKey);
        if (!isStoreLocked)
        {
            _lockedRecordKeys.Remove(lockKey);
        }

        return _lockedRecordKeys.Contains(lockKey) || isStoreLocked;
    }

    private async Task<bool> TryAcquireRecordLockAsync(string? reportCode, string action)
    {
        if (string.IsNullOrWhiteSpace(reportCode) || string.Equals(reportCode, "N/A", StringComparison.OrdinalIgnoreCase))
        {
            await _notificationHelper.ShowWarningAsync("Unable to lock record graph because report code is missing for this location.");
            return false;
        }

        var lockKey = LiveUpdateRecordLock.BuildKey(reportCode);
        var isStoreLocked = RecordLockStateStore.IsLockKeyLocked(lockKey);
        if (_lockedRecordKeys.Contains(lockKey) || isStoreLocked)
        {
            await _notificationHelper.ShowWarningAsync($"Report {reportCode} and related records are locked by another session.");
            return false;
        }

        _activeRecordLockKey = lockKey;
        _activeReportCode = reportCode;
        _lockedRecordKeys.Add(lockKey);
        await _reportGraphLockService.TryAcquireAsync(
            reportCode,
            BuildCurrentSessionKey(),
            _currentUserService?.UserCode,
            nameof(HazardLocationListing),
            nameof(HazardLocation),
            action);
        return true;
    }

    private async Task ReleaseActiveRecordLockAsync(string action)
    {
        var lockKey = _activeRecordLockKey;
        if (string.IsNullOrWhiteSpace(lockKey) && !string.IsNullOrWhiteSpace(_activeReportCode))
        {
            lockKey = LiveUpdateRecordLock.BuildKey(_activeReportCode);
        }

        if (string.IsNullOrWhiteSpace(lockKey))
        {
            return;
        }

        _activeRecordLockKey = string.Empty;
        _activeReportCode = string.Empty;
        _lockedRecordKeys.Remove(lockKey);
        await _reportGraphLockService.ReleaseAsync(
            LiveUpdateRecordLock.TryGetReportCode(lockKey, out var reportCode) ? reportCode : _activeReportCode,
            BuildCurrentSessionKey(),
            _currentUserService?.UserCode,
            nameof(HazardLocationListing),
            nameof(HazardLocation),
            action);
    }

    private async Task PublishRecordLockAsync(string lockKey, bool isLocked, string action)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = nameof(HazardLocationListing),
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action, _currentUserService?.UserCode),
            EntityType = nameof(HazardLocation),
            EntityCode = lockKey
        });
    }
    #endregion

    #region Data Loading Methods
    private async Task LoadInitialData()
    {
        try
        {
            _isLoading = true;
            StateHasChanged();

            _logger.LogInformation("Loading hazard locations for listing view");

            var query = new GetAllHazardLocationsQuery();
            var result = await _mediator.SendAsync(query, CancellationToken.None);

            await LoadHazardReportMapAsync();

            if (result.IsSuccess && result.Value is not null)
            {
                _allLocations = result.Value.ToList(); // Store all locations for filtering/sorting
                _locations = _allLocations.Take(15).ToList(); // Initially show first page
                _totalCount = _allLocations.Count();
                _logger.LogInformation("Loaded {Count} hazard locations for listing", _totalCount);

                // Show success notification if we have data
                if (_totalCount > 0)
                {
                    await ShowSuccessAsyncNotification($"{_totalCount} hazard locations");
                }
                else
                {
                    await ShowInfoAsyncNotification("No hazard locations found");
                }
            }
            else
            {
                // Initialize with empty lists to prevent null reference issues
                _allLocations = new List<HazardLocation>();
                _locations = _allLocations;
                _totalCount = 0;
                
                await ShowErrorAsyncNotification("Failed to load hazard locations");
                _logger.LogError("Failed to load hazard locations: {Error}", result.Error?.Message);
            }
        }
        catch (Exception ex)
        {
            // Ensure we always have valid collections even if an error occurs
            _allLocations = new List<HazardLocation>();
            _locations = _allLocations;
            _totalCount = 0;
            
            _logger.LogError(ex, "Error loading hazard locations");
            await ShowErrorAsyncNotification($"Error loading hazard locations: {ex.Message}");
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }

    private async Task LoadHazardReportMapAsync()
    {
        try
        {
            var hazardsResult = await _mediator.SendAsync(new GetAllHazardsQuery(), CancellationToken.None);
            _hazardCodeToReportCodeMap.Clear();

            if (hazardsResult.IsSuccess && hazardsResult.Value is not null)
            {
                foreach (var hazard in hazardsResult.Value)
                {
                    if (!string.IsNullOrWhiteSpace(hazard.Code) && !string.IsNullOrWhiteSpace(hazard.ReportCode))
                    {
                        _hazardCodeToReportCodeMap[hazard.Code] = hazard.ReportCode;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to load hazard/report mappings for HazardLocation listing");
            _hazardCodeToReportCodeMap.Clear();
        }
    }

    private string GetReportCodeForLocation(HazardLocation location)
    {
        if (!string.IsNullOrWhiteSpace(location.HazardCode)
            && _hazardCodeToReportCodeMap.TryGetValue(location.HazardCode, out var reportCode)
            && !string.IsNullOrWhiteSpace(reportCode))
        {
            return reportCode;
        }

        return "N/A";
    }

    private async Task LoadData(LoadDataArgs args)
    {
        try
        {
            _isLoading = true;
            StateHasChanged();

            _logger.LogInformation("LoadData called with Skip: {Skip}, Top: {Top}, OrderBy: {OrderBy}, Filters: {FiltersCount}", 
                args.Skip, args.Top, args.OrderBy, args.Filters?.Count() ?? 0);

            // If we don't have all locations yet, load them first
            if (_allLocations is null || !_allLocations.Any())
            {
                _logger.LogInformation("No locations cached, loading initial data");
                await LoadInitialData();
                return;
            }

            // Start with all locations
            var query = _allLocations.AsQueryable();
            _logger.LogInformation("Starting with {Count} total locations", query.Count());

            // Apply filtering
            if (args.Filters is not null && args.Filters.Any())
            {
                query = ApplyFiltering(query, args);
                _logger.LogInformation("After filtering: {Count} locations", query.Count());
            }

            // Get total count after filtering but before paging
            _totalCount = query.Count();

            // Apply sorting
            if (!string.IsNullOrEmpty(args.OrderBy))
            {
                _logger.LogInformation("Applying sorting: {OrderBy}", args.OrderBy);
                query = ApplySorting(query, args.OrderBy);
                _logger.LogInformation("Sorting applied successfully");
            }
            else
            {
                // Default sorting by CreatedDate descending
                _logger.LogInformation("Applying default sort by CreatedDate");
                query = query.OrderByDescending(l => l.CreatedDate ?? DateTime.MinValue);
            }

            // Apply paging
            if (args.Skip.HasValue && args.Skip > 0)
            {
                _logger.LogInformation("Applying skip: {Skip}", args.Skip);
                query = query.Skip(args.Skip.Value);
            }

            const int pageSize = 15;
            _logger.LogInformation("Applying take: {Top}", pageSize);
            query = query.Take(pageSize);

            _locations = query.ToList();

            _logger.LogInformation("Applied filtering/sorting/paging. Showing {Count} of {Total} locations", 
                _locations.Count(), _totalCount);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in LoadData with args: Skip={Skip}, Top={Top}, OrderBy={OrderBy}, Filters={FiltersCount}", 
                args.Skip, args.Top, args.OrderBy, args.Filters?.Count() ?? 0);
            await ShowErrorAsyncNotification($"Error loading data: {ex.Message}");
            
            // Fallback to show all data without filtering/sorting
            try
            {
                _locations = _allLocations ?? new List<HazardLocation>();
                _totalCount = _locations.Count();
            }
            catch (Exception fallbackEx)
            {
                _logger.LogError(fallbackEx, "Error in LoadData fallback");
                _locations = new List<HazardLocation>();
                _totalCount = 0;
            }
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }

    /// <summary>
    /// Apply filtering based on Radzen DataGrid filter arguments
    /// </summary>
    private IQueryable<HazardLocation> ApplyFiltering(IQueryable<HazardLocation> query, LoadDataArgs args)
    {
        try
        {
            _logger.LogInformation("ApplyFiltering called with Filters count: {FilterCount}", args.Filters?.Count() ?? 0);

            // Handle advanced column-specific filters
            if (args.Filters is not null && args.Filters.Any())
            {
                _logger.LogInformation("Applying {Count} advanced filters", args.Filters.Count());
                
                foreach (var filter in args.Filters)
                {
                    var columnName = filter.Property?.ToLower();
                    var filterValue = filter.FilterValue?.ToString()?.ToLower();
                    var filterOperator = filter.FilterOperator;

                    _logger.LogInformation("Processing filter - Column: {Column}, Value: {Value}, Operator: {Operator}", 
                        columnName, filterValue, filterOperator);

                    if (string.IsNullOrEmpty(filterValue)) continue;

                    switch (columnName)
                    {
                        case "reportcode":
                            query = ApplyComputedStringFilter(query, GetReportCodeForLocation, filterValue, filterOperator);
                            break;
                        case "code":
                            query = ApplyStringFilter(query, l => l.Code, filterValue, filterOperator);
                            break;
                        case "hazardcode":
                            query = ApplyHazardOrReportCodeFilter(query, filterValue, filterOperator);
                            break;
                        case "description":
                            query = ApplyStringFilter(query, l => l.Description, filterValue, filterOperator);
                            break;
                        case "createdby":
                            query = ApplyStringFilter(query, l => l.CreatedBy, filterValue, filterOperator);
                            break;
                        case "latitude":
                            if (decimal.TryParse(filter.FilterValue?.ToString(), out var latValue))
                            {
                                query = ApplyDecimalFilter(query, l => l.Latitude, latValue, filterOperator);
                            }
                            break;
                        case "longitude":
                            if (decimal.TryParse(filter.FilterValue?.ToString(), out var lonValue))
                            {
                                query = ApplyDecimalFilter(query, l => l.Longitude, lonValue, filterOperator);
                            }
                            break;
                        case "createddate":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var createdDateValue))
                            {
                                query = ApplyDateFilter(query, l => l.CreatedDate, createdDateValue, filterOperator);
                            }
                            break;
                        case "dateselected":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var selectedDateValue))
                            {
                                query = ApplyDateFilter(query, l => l.DateSelected, selectedDateValue, filterOperator);
                            }
                            break;
                        default:
                            _logger.LogWarning("Unknown filter column: {ColumnName}", columnName);
                            break;
                    }
                }
            }

            return query;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying filters - Filters: {@Filters}", 
                args.Filters?.Select(f => new { f.Property, f.FilterValue, f.FilterOperator }));
            return query; // Return unfiltered query if filtering fails
        }
    }

    /// <summary>
    /// Apply string-based filtering with different operators
    /// </summary>
    private IQueryable<HazardLocation> ApplyStringFilter(IQueryable<HazardLocation> query, Expression<Func<HazardLocation, string?>> propertySelector, string filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Contains => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().Contains(filterValue))),
            FilterOperator.StartsWith => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().StartsWith(filterValue))),
            FilterOperator.EndsWith => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().EndsWith(filterValue))),
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower() == filterValue)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => string.IsNullOrEmpty(value) || value.ToLower() != filterValue)),
            _ => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().Contains(filterValue)))
        };
    }

    private static IQueryable<HazardLocation> ApplyComputedStringFilter(
        IQueryable<HazardLocation> query,
        Func<HazardLocation, string?> valueSelector,
        string filterValue,
        FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Contains => query.Where(l => (valueSelector(l) ?? string.Empty).Contains(filterValue, StringComparison.OrdinalIgnoreCase)),
            FilterOperator.StartsWith => query.Where(l => (valueSelector(l) ?? string.Empty).StartsWith(filterValue, StringComparison.OrdinalIgnoreCase)),
            FilterOperator.EndsWith => query.Where(l => (valueSelector(l) ?? string.Empty).EndsWith(filterValue, StringComparison.OrdinalIgnoreCase)),
            FilterOperator.Equals => query.Where(l => string.Equals(valueSelector(l) ?? string.Empty, filterValue, StringComparison.OrdinalIgnoreCase)),
            FilterOperator.NotEquals => query.Where(l => !string.Equals(valueSelector(l) ?? string.Empty, filterValue, StringComparison.OrdinalIgnoreCase)),
            _ => query.Where(l => (valueSelector(l) ?? string.Empty).Contains(filterValue, StringComparison.OrdinalIgnoreCase))
        };
    }

    private IQueryable<HazardLocation> ApplyHazardOrReportCodeFilter(
        IQueryable<HazardLocation> query,
        string filterValue,
        FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Contains => query.Where(l =>
                (l.HazardCode ?? string.Empty).Contains(filterValue, StringComparison.OrdinalIgnoreCase)
                || (GetReportCodeForLocation(l) ?? string.Empty).Contains(filterValue, StringComparison.OrdinalIgnoreCase)),
            FilterOperator.StartsWith => query.Where(l =>
                (l.HazardCode ?? string.Empty).StartsWith(filterValue, StringComparison.OrdinalIgnoreCase)
                || (GetReportCodeForLocation(l) ?? string.Empty).StartsWith(filterValue, StringComparison.OrdinalIgnoreCase)),
            FilterOperator.EndsWith => query.Where(l =>
                (l.HazardCode ?? string.Empty).EndsWith(filterValue, StringComparison.OrdinalIgnoreCase)
                || (GetReportCodeForLocation(l) ?? string.Empty).EndsWith(filterValue, StringComparison.OrdinalIgnoreCase)),
            FilterOperator.Equals => query.Where(l =>
                string.Equals(l.HazardCode ?? string.Empty, filterValue, StringComparison.OrdinalIgnoreCase)
                || string.Equals(GetReportCodeForLocation(l) ?? string.Empty, filterValue, StringComparison.OrdinalIgnoreCase)),
            FilterOperator.NotEquals => query.Where(l =>
                !string.Equals(l.HazardCode ?? string.Empty, filterValue, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(GetReportCodeForLocation(l) ?? string.Empty, filterValue, StringComparison.OrdinalIgnoreCase)),
            _ => query.Where(l =>
                (l.HazardCode ?? string.Empty).Contains(filterValue, StringComparison.OrdinalIgnoreCase)
                || (GetReportCodeForLocation(l) ?? string.Empty).Contains(filterValue, StringComparison.OrdinalIgnoreCase))
        };
    }

    /// <summary>
    /// Apply decimal-based filtering (for Latitude, Longitude, etc.)
    /// </summary>
    private IQueryable<HazardLocation> ApplyDecimalFilter(IQueryable<HazardLocation> query, Expression<Func<HazardLocation, decimal?>> propertySelector, decimal filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value == filterValue)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => !value.HasValue || value.Value != filterValue)),
            FilterOperator.LessThan => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value < filterValue)),
            FilterOperator.LessThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value <= filterValue)),
            FilterOperator.GreaterThan => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value > filterValue)),
            FilterOperator.GreaterThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value >= filterValue)),
            _ => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value == filterValue))
        };
    }

    /// <summary>
    /// Apply date-based filtering with different operators
    /// </summary>
    private IQueryable<HazardLocation> ApplyDateFilter(IQueryable<HazardLocation> query, Expression<Func<HazardLocation, DateTime?>> propertySelector, DateTime filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date == filterValue.Date)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => !value.HasValue || value.Value.Date != filterValue.Date)),
            FilterOperator.LessThan => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date < filterValue.Date)),
            FilterOperator.LessThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date <= filterValue.Date)),
            FilterOperator.GreaterThan => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date > filterValue.Date)),
            FilterOperator.GreaterThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date >= filterValue.Date)),
            _ => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date == filterValue.Date))
        };
    }

    /// <summary>
    /// Apply date-based filtering for non-nullable DateTime
    /// </summary>
    private IQueryable<HazardLocation> ApplyDateFilter(IQueryable<HazardLocation> query, Expression<Func<HazardLocation, DateTime>> propertySelector, DateTime filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => value.Date == filterValue.Date)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => value.Date != filterValue.Date)),
            FilterOperator.LessThan => query.Where(CombineExpressions(propertySelector, value => value.Date < filterValue.Date)),
            FilterOperator.LessThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value.Date <= filterValue.Date)),
            FilterOperator.GreaterThan => query.Where(CombineExpressions(propertySelector, value => value.Date > filterValue.Date)),
            FilterOperator.GreaterThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value.Date >= filterValue.Date)),
            _ => query.Where(CombineExpressions(propertySelector, value => value.Date == filterValue.Date))
        };
    }

    /// <summary>
    /// Combine property selector with condition expression
    /// </summary>
    private Expression<Func<HazardLocation, bool>> CombineExpressions<T>(Expression<Func<HazardLocation, T>> propertySelector, Expression<Func<T, bool>> condition)
    {
        var parameter = propertySelector.Parameters[0];
        var property = propertySelector.Body;
        var conditionBody = condition.Body;
        var conditionParameter = condition.Parameters[0];

        // Replace the condition parameter with the property expression
        var visitor = new ParameterReplacementVisitor(conditionParameter, property);
        var newConditionBody = visitor.Visit(conditionBody);

        return Expression.Lambda<Func<HazardLocation, bool>>(newConditionBody, parameter);
    }

    /// <summary>
    /// Apply sorting based on OrderBy parameter from Radzen DataGrid
    /// </summary>
    private IQueryable<HazardLocation> ApplySorting(IQueryable<HazardLocation> query, string orderBy)
    {
        try
        {
            if (string.IsNullOrEmpty(orderBy)) return query;

            var parts = orderBy.Split(' ');
            var propertyName = parts[0].ToLower();
            var isDescending = parts.Length > 1 && parts[1].ToLower() == "desc";

            _logger.LogInformation("Applying sorting: Property={PropertyName}, Descending={IsDescending}", propertyName, isDescending);

            return propertyName switch
            {
                "reportcode" => isDescending
                    ? query.OrderByDescending(l => GetReportCodeForLocation(l))
                    : query.OrderBy(l => GetReportCodeForLocation(l)),
                "code" => isDescending ? query.OrderByDescending(l => l.Code ?? "") : query.OrderBy(l => l.Code ?? ""),
                "hazardcode" => isDescending ? query.OrderByDescending(l => l.HazardCode ?? "") : query.OrderBy(l => l.HazardCode ?? ""),
                "description" => isDescending ? query.OrderByDescending(l => l.Description ?? "") : query.OrderBy(l => l.Description ?? ""),
                "createdby" => isDescending ? query.OrderByDescending(l => l.CreatedBy ?? "") : query.OrderBy(l => l.CreatedBy ?? ""),
                "latitude" => isDescending ? query.OrderByDescending(l => l.Latitude) : query.OrderBy(l => l.Latitude),
                "longitude" => isDescending ? query.OrderByDescending(l => l.Longitude) : query.OrderBy(l => l.Longitude),
                "createddate" => isDescending ? query.OrderByDescending(l => l.CreatedDate) : query.OrderBy(l => l.CreatedDate),
                "updateddate" => isDescending ? query.OrderByDescending(l => l.UpdatedDate) : query.OrderBy(l => l.UpdatedDate),
                "dateselected" => isDescending ? query.OrderByDescending(l => l.DateSelected) : query.OrderBy(l => l.DateSelected),
                _ => query.OrderByDescending(l => l.CreatedDate ?? DateTime.MinValue) // Default sort with null handling
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying sorting for OrderBy: {OrderBy}", orderBy);
            return query.OrderByDescending(l => l.CreatedDate ?? DateTime.MinValue); // Fallback to default sort
        }
    }
    #endregion

    #region Helper Methods - Keep existing functionality but improved
    private static Expression<Func<HazardLocation, object>> GetPropertyExpression(string propertyName)
    {
        var parameter = Expression.Parameter(typeof(HazardLocation), "x");
        var property = Expression.Property(parameter, propertyName);
        var conversion = Expression.Convert(property, typeof(object));
        return Expression.Lambda<Func<HazardLocation, object>>(conversion, parameter);
    }

    /// <summary>
    /// Check if a HazardLocation has valid coordinates for mapping
    /// </summary>
    public bool HasValidCoordinates(HazardLocation location)
    {
        return location.Latitude.HasValue && location.Longitude.HasValue &&
               location.Latitude.Value != 0 && location.Longitude.Value != 0;
    }

    /// <summary>
    /// Shows error notification to user
    /// </summary>
    private async Task ShowErrorAsyncNotification(string message)
    {
        await _notificationHelper.ShowErrorAsync(message);
    }

    /// <summary>
    /// Shows success notification to user
    /// </summary>
    private async Task ShowSuccessAsyncNotification(string message)
    {
        await _notificationHelper.ShowSuccessAsync(message);
    }

    /// <summary>
    /// Shows info notification to user
    /// </summary>
    private async Task ShowInfoAsyncNotification(string message)
    {
        await _notificationHelper.ShowInfoAsync(message);
    }
    #endregion

    #region Action Methods - Enhanced with better error handling
    /// <summary>
    /// Show location map in modal dialog
    /// </summary>
    private async Task ViewLocationMap(HazardLocation location)
    {
        var reportCode = GetReportCodeForLocation(location);
        if (!await TryAcquireRecordLockAsync(reportCode, "ViewMapOpen").ConfigureAwait(false))
        {
            return;
        }

        try
        {
            _logger.LogInformation("Opening location map for hazard location: {LocationCode}", location.Code);

            if (!HasValidCoordinates(location))
            {
                await ReleaseActiveRecordLockAsync("ViewMapNoCoordinates").ConfigureAwait(false);
                await ShowErrorAsyncNotification("This location does not have valid coordinates to display on the map.");
                return;
            }

            // First, get the associated Hazard entity to provide standardized map input data
            var hazard = await GetHazardForLocation(location);
            
            if (hazard is null)
            {
                await ReleaseActiveRecordLockAsync("ViewMapNoHazard").ConfigureAwait(false);
                await ShowErrorAsyncNotification($"Could not find associated hazard for location {location.Code}");
                return;
            }

            var title = $"{location.Code} - Location Map";
            var subtitle = !string.IsNullOrEmpty(location.Description) 
                ? location.Description 
                : $"Hazard: {location.HazardCode}";

            _selectedMapLocation = location;
            _selectedMapHazard = hazard;
            _selectedMapTitle = title;
            _selectedMapSubtitle = subtitle;
            _showLocationMapModal = true;

            await ShowInfoAsyncNotification($"Opened location map for {location.Code}");
            await InvokeAsync(StateHasChanged);
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("ViewMapFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error opening location map for {LocationCode}", location.Code);
            await ShowErrorAsyncNotification("Error opening location map");
        }
    }

    private async Task CloseLocationMapModal()
    {
        _showLocationMapModal = false;
        _selectedMapLocation = null;
        _selectedMapHazard = null;
        _selectedMapTitle = string.Empty;
        _selectedMapSubtitle = string.Empty;

        await ReleaseActiveRecordLockAsync("ViewMapClosed").ConfigureAwait(false);
        await InvokeAsync(StateHasChanged);
    }

    /// <summary>
    /// Get the associated Hazard entity for a HazardLocation
    /// </summary>
    private async Task<Hazard?> GetHazardForLocation(HazardLocation location)
    {
        try
        {
            if (string.IsNullOrEmpty(location.HazardCode))
                return null;

            var hazardQuery = new GetHazardByCodeQuery(new HazardID(location.HazardCode));
            var hazardResult = await _mediator.SendAsync(hazardQuery, CancellationToken.None);

            if (hazardResult.IsSuccess && hazardResult.Value is not null)
            {
                return hazardResult.Value;
            }

            _logger.LogWarning("Could not find hazard {HazardCode} for location {LocationCode}", location.HazardCode, location.Code);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading hazard {HazardCode} for location {LocationCode}", location.HazardCode, location.Code);
            return null;
        }
    }

    private void ShowActions(HazardLocation location)
    {
        _logger.LogInformation("Actions requested for hazard location: {Code}", location.Code);
    }

    private async Task ValidateLocation(HazardLocation location)
    {
        var reportCode = GetReportCodeForLocation(location);
        if (!await TryAcquireRecordLockAsync(reportCode, "ValidateStart").ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (location is null || string.IsNullOrWhiteSpace(location.Code))
            {
                await ShowErrorAsyncNotification("Invalid location selected.");
                return;
            }

            if (location.IsValidated)
            {
                await ShowInfoAsyncNotification($"Location {location.Code} is already validated.");
                return;
            }

            var confirmResult = await _dialogService.Confirm(
                $"Validate location '{location.Code}'? This will set IsValidated to true.",
                "Confirm Location Validation",
                new ConfirmOptions
                {
                    OkButtonText = "Validate",
                    CancelButtonText = "Cancel"
                });

            if (confirmResult != true)
            {
                await ReleaseActiveRecordLockAsync("ValidateCancelled").ConfigureAwait(false);
                return;
            }

            location.IsValidated = true;

            var command = new UpdateHazardLocationCommand(location);
            var result = await _mediator.SendAsync(command, CancellationToken.None);

            if (!result.IsSuccess)
            {
                location.IsValidated = false;
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to validate location.");
                return;
            }

            await ShowSuccessAsyncNotification($"Location {location.Code} validated successfully.");
            await _locationsGrid!.Reload();
            StateHasChanged();
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("ValidateFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error validating location {LocationCode}", location?.Code);
            await ShowErrorAsyncNotification("Error validating location.");
        }
        finally
        {
            await ReleaseActiveRecordLockAsync("ValidateCompleted").ConfigureAwait(false);
        }
    }
    #endregion
}

