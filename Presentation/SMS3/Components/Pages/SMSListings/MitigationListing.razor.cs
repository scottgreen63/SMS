using System.Linq.Expressions;

using SMS_Application.Interfaces;
using SMS_Application.Commands;
using SMS_Application.Queries;

using SMS_Domain.Entities;
using SMS_Domain.Events;
using SMS_Domain.Enums;
using SMS_Domain.Errors;
using SMS_Domain.ValueObjects;

using Radzen;

using SMS_Shared.Configuration;

using SMS3.Components.Shared;
using SMS3.Components.Shared.UIHelpers;
using SMS3.Configuration.Extensions;
using SMS3.Hubs.Contracts;

namespace SMS3.Components.Pages.SMSListings;

/// <summary>
/// Mitigation Listing Component - Enhanced with full CRUD operations and advanced filtering
/// Provides comprehensive data grid listing with view details, edit navigation, and delete functionality
/// </summary>
public partial class MitigationListing : ComponentBase, IEventReceiver, IDisposable
{
    private string _basicTextStyle = "font-size:smaller;font-weight: 600";

    #region Parameters
    [Parameter] public string? ReportId { get; set; }
    [Parameter] public string? HazardCode { get; set; }
    [Parameter] public bool ShowBulkApprove { get; set; } = true;
    [Parameter] public string Title { get; set; } = "Mitigations";
    #endregion

    #region Dependencies
    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private ILogger<MitigationListing> _logger { get; set; } = default!;
    [Inject] private IBaseEventBus _eventBus { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;

    [Inject] private DialogService _dialogService { get; set; } = default!;
    [Inject] private NavigationManager _navigation { get; set; } = default!;
    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;
    [Inject] private ILiveUpdatesPublisher _liveUpdatesPublisher { get; set; } = default!;
    [Inject] private IRecordLockLeaseCoordinator _recordLockLeaseCoordinator { get; set; } = default!;
    [Inject] private IReportGraphLockService _reportGraphLockService { get; set; } = default!;
    #endregion

    #region Properties
    private RadzenDataGrid<Mitigation>? _mitigationsGrid;
    private IEnumerable<Mitigation> _mitigations = new List<Mitigation>();
    private List<Mitigation> _allMitigations = new List<Mitigation>(); // Store all mitigations for client-side filtering
    private IEnumerable<Mitigation> _selectedMitigations = new List<Mitigation>();
    private int _totalCount;
    private bool _isLoading = false;
    private bool _showViewDialog = false;
    private bool _showBulkApprovalDialog = false;
    private bool _isProcessingBulkApproval = false;
    private Mitigation? _selectedMitigation = null;
    private bool _showDescriptionModal = false;
    private string _selectedDescriptionTitle = string.Empty;
    private string _selectedDescription = string.Empty;
    private readonly HashSet<string> _lockedRecordKeys = new(StringComparer.OrdinalIgnoreCase);
    private string _activeRecordLockKey = string.Empty;
    private string _activeReportCode = string.Empty;
    private bool _holdRecordLockAcrossNavigation = false;

    // For context display
    private Hazard? _contextHazard = null;
    private Report? _contextReport = null;
    #endregion
    
    #region Lifecycle Methods
    protected override async Task OnInitializedAsync()
    {
        EventBusDispatcher.Register(this, _currentUserService?.UserCode ?? string.Empty, BuildCurrentSessionKey());
        HydrateLockedRecordKeys();
        await LoadContextData();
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
        if (!_holdRecordLockAcrossNavigation)
        {
            _reportGraphLockService.StopHeartbeat(BuildCurrentSessionKey());
            _ = InvokeAsync(() => ReleaseActiveRecordLockAsync("NavigationAway"));
        }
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
                if (_mitigationsGrid is not null)
                {
                    await _mitigationsGrid.Reload();
                }
            }

            StateHasChanged();
        });
    }

    private string BuildCurrentSessionKey()
    {
        return $"mitigation-listing:{_currentUserService?.UserCode}:{GetHashCode()}";
    }

    private bool IsRecordLocked(string? reportCode)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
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
        if (string.IsNullOrWhiteSpace(reportCode))
        {
            await _notificationHelper.ShowWarningAsync("Unable to lock record graph because report code is missing.");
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
            nameof(MitigationListing),
            nameof(Mitigation),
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
        _holdRecordLockAcrossNavigation = false;
        _lockedRecordKeys.Remove(lockKey);
        await _reportGraphLockService.ReleaseAsync(
            LiveUpdateRecordLock.TryGetReportCode(lockKey, out var reportCode) ? reportCode : _activeReportCode,
            BuildCurrentSessionKey(),
            _currentUserService?.UserCode,
            nameof(MitigationListing),
            nameof(Mitigation),
            action);
    }

    private async Task PublishRecordLockAsync(string lockKey, bool isLocked, string action)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = nameof(MitigationListing),
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action, _currentUserService?.UserCode),
            EntityType = nameof(Mitigation),
            EntityCode = lockKey
        });
    }

    protected override async Task OnParametersSetAsync()
    {
        // Reload data when parameters change
        await LoadContextData();
        await LoadInitialData();
    }
    #endregion

    #region Context Loading Methods
    private async Task LoadContextData()
    {
        try
        {
            // Load hazard context if provided
            if (!string.IsNullOrEmpty(HazardCode))
            {
                var hazardQuery = new GetHazardByCodeQuery(new HazardID(HazardCode));
                var hazardResult = await _mediator.SendAsync(hazardQuery, CancellationToken.None);

                if (hazardResult.IsSuccess && hazardResult.Value is not null)
                {
                    _contextHazard = hazardResult.Value;
                    _logger.LogInformation("Loaded context hazard: {HazardCode}", HazardCode);
                }
            }

            // Load report context if provided
            if (!string.IsNullOrEmpty(ReportId))
            {
                var reportQuery = new GetReportByCodeQuery(new ReportID(ReportId));
                var reportResult = await _mediator.SendAsync(reportQuery, CancellationToken.None);

                if (reportResult.IsSuccess && reportResult.Value is not null)
                {
                    _contextReport = reportResult.Value;
                    _logger.LogInformation("Loaded context report: {ReportId}", ReportId);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading mitigations for Report: {ReportId}, Hazard: {HazardCode}", ReportId ?? "null", HazardCode ?? "null");
        }
    }
    #endregion

    #region Data Loading Methods
    private async Task LoadInitialData()
    {
        try
        {
            _isLoading = true;
            StateHasChanged();

            _logger.LogInformation("Loading mitigations for listing view");

            if (!string.IsNullOrEmpty(HazardCode))
            {
                // Load mitigations for specific hazard
                var query = new GetMitigationsByHazardCodeQuery(HazardCode);
                var result = await _mediator.SendAsync(query, CancellationToken.None);

                if (result.IsSuccess && result.Value is not null)
                {
                    var hazardMitigations = result.Value.ToList();

                    // Further filter by report if provided
                    if (!string.IsNullOrEmpty(ReportId) && _contextHazard?.ReportCode is not null)
                    {
                        hazardMitigations = hazardMitigations
                            .Where(m => _contextHazard.ReportCode.Equals(ReportId, StringComparison.OrdinalIgnoreCase))
                            .ToList();
                    }

                    _allMitigations = hazardMitigations;
                    _logger.LogInformation("Loaded {Count} mitigations for hazard {HazardCode}", _allMitigations.Count, HazardCode);
                }
                else
                {
                    _allMitigations = new List<Mitigation>();
                    _logger.LogInformation("No mitigations found for hazard {HazardCode}", HazardCode);
                }
            }
            else
            {
                // Load all mitigations
                var query = new GetAllMitigationsQuery();
                var result = await _mediator.SendAsync(query, CancellationToken.None);

                if (result.IsSuccess && result.Value is not null)
                {
                    _allMitigations = result.Value.ToList();
                    _logger.LogInformation("Loaded {Count} total mitigations", _allMitigations.Count);
                }
                else
                {
                    _allMitigations = new List<Mitigation>();
                    await _notificationHelper.ShowErrorAsync("Failed to load mitigations");
                    _logger.LogError("Failed to load mitigations");
                }
            }

            // Enrich mitigations with related hazard/report fields used by the listing UI
            await EnrichMitigationsWithContextFields();

            // Initially show first page
            _mitigations = _allMitigations.Take(15).ToList();
            _totalCount = _allMitigations.Count;

            // Show success/info notification based on loaded row count
            if (_totalCount > 0)
            {
                    await _notificationHelper.ShowSuccessAsync($"{_totalCount} mitigations");
            }
            else
            {
                    await _notificationHelper.ShowInfoAsync("No mitigations found");
                _logger.LogInformation("No mitigations found for current listing context");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading mitigations");
            await _notificationHelper.ShowErrorAsync($"Error loading mitigations: {ex.Message}");
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }

    private async Task LoadData(LoadDataArgs args)
    {
        try
        {
            _isLoading = true;
            StateHasChanged();

            _logger.LogInformation("LoadData called with Skip: {Skip}, Top: {Top}, OrderBy: {OrderBy}, Filters: {FiltersCount}", 
                args.Skip, args.Top, args.OrderBy, args.Filters?.Count() ?? 0);

            // If we don't have mitigations cached yet, load them first
            if (_allMitigations is null || !_allMitigations.Any())
            {
                _logger.LogInformation("No mitigations cached, loading initial data");
                await LoadInitialData();
                return;
            }

            // Start with all mitigations
            var query = _allMitigations.AsQueryable();
            _logger.LogInformation("Starting with {Count} total mitigations", query.Count());

            // Apply filtering
            if (args.Filters is not null && args.Filters.Any())
            {
                query = ApplyFiltering(query, args);
                _logger.LogInformation("After filtering: {Count} mitigations", query.Count());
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
                query = query.OrderByDescending(m => m.CreatedDate ?? DateTime.MinValue);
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

            _mitigations = query.ToList();

            _logger.LogInformation("Applied filtering/sorting/paging. Showing {Count} of {Total} mitigations", 
                _mitigations.Count(), _totalCount);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in LoadData with args: Skip={Skip}, Top={Top}, OrderBy={OrderBy}, Filters={FiltersCount}", 
                args.Skip, args.Top, args.OrderBy, args.Filters?.Count() ?? 0);
            await _notificationHelper.ShowErrorAsync($"Error loading data: {ex.Message}");
            
            // Fallback to show all data without filtering/sorting
            try
            {
                _mitigations = _allMitigations ?? new List<Mitigation>();
                _totalCount = _mitigations.Count();
            }
            catch (Exception fallbackEx)
            {
                _logger.LogError(fallbackEx, "Error in LoadData fallback");
                _mitigations = new List<Mitigation>();
                _totalCount = 0;
            }
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }
    #endregion

    #region Filtering and Sorting Methods
    private IQueryable<Mitigation> ApplyFiltering(IQueryable<Mitigation> query, LoadDataArgs args)
    {
        try
        {
            // Handle advanced column-specific filters
            if (args.Filters is not null && args.Filters.Any())
            {
                foreach (var filter in args.Filters)
                {
                    var columnName = filter.Property?.ToLower();
                    var filterValue = filter.FilterValue?.ToString()?.ToLower();
                    var filterOperator = filter.FilterOperator;

                    if (string.IsNullOrEmpty(filterValue)) continue;

                    switch (columnName)
                    {
                        case "reportcode":
                            query = ApplyStringFilter(query, m => m.ReportCode, filterValue, filterOperator);
                            break;
                        case "hazardcode":
                            query = ApplyStringFilter(query, m => m.HazardCode, filterValue, filterOperator);
                            break;
                        case "code":
                            query = ApplyStringFilter(query, m => m.Code, filterValue, filterOperator);
                            break;
                        case "name":
                            query = ApplyStringFilter(query, m => m.Name, filterValue, filterOperator);
                            break;
                        case "description":
                            query = ApplyStringFilter(query, m => m.Description, filterValue, filterOperator);
                            break;
                        case "status":
                            query = ApplyEnumFilter(query, m => m.Status.ToString(), filterValue, filterOperator);
                            break;
                        case "progress":
                            if (int.TryParse(filter.FilterValue?.ToString(), out var progressValue))
                            {
                                query = ApplyNumericFilter(query, m => m.Progress, progressValue, filterOperator);
                            }
                            break;
                        case "targetdate":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var dateValue))
                            {
                                query = ApplyDateFilter(query, m => m.TargetDate, dateValue, filterOperator);
                            }
                            break;
                    }
                }
            }

            return query;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying filters");
            return query; // Return unfiltered query if filtering fails
        }
    }

    private IQueryable<Mitigation> ApplyStringFilter(IQueryable<Mitigation> query, Expression<Func<Mitigation, string?>> propertySelector, string filterValue, FilterOperator filterOperator)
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

    private IQueryable<Mitigation> ApplyEnumFilter(IQueryable<Mitigation> query, Expression<Func<Mitigation, string?>> propertySelector, string filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower() == filterValue)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => string.IsNullOrEmpty(value) || value.ToLower() != filterValue)),
            FilterOperator.Contains => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().Contains(filterValue))),
            _ => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower() == filterValue))
        };
    }

    private IQueryable<Mitigation> ApplyNumericFilter(IQueryable<Mitigation> query, Expression<Func<Mitigation, int>> propertySelector, int filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => value == filterValue)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => value != filterValue)),
            FilterOperator.LessThan => query.Where(CombineExpressions(propertySelector, value => value < filterValue)),
            FilterOperator.LessThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value <= filterValue)),
            FilterOperator.GreaterThan => query.Where(CombineExpressions(propertySelector, value => value > filterValue)),
            FilterOperator.GreaterThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value >= filterValue)),
            _ => query.Where(CombineExpressions(propertySelector, value => value == filterValue))
        };
    }

    private IQueryable<Mitigation> ApplyDateFilter(IQueryable<Mitigation> query, Expression<Func<Mitigation, DateTime?>> propertySelector, DateTime filterValue, FilterOperator filterOperator)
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

    private Expression<Func<Mitigation, bool>> CombineExpressions<T>(Expression<Func<Mitigation, T>> propertySelector, Expression<Func<T, bool>> condition)
    {
        var parameter = propertySelector.Parameters[0];
        var property = propertySelector.Body;
        var conditionBody = condition.Body;
        var conditionParameter = condition.Parameters[0];

        // Replace the condition parameter with the property expression
        var visitor = new ParameterReplacementVisitor(conditionParameter, property);
        var newConditionBody = visitor.Visit(conditionBody);

        return Expression.Lambda<Func<Mitigation, bool>>(newConditionBody, parameter);
    }

    private IQueryable<Mitigation> ApplySorting(IQueryable<Mitigation> query, string orderBy)
    {
        try
        {
            if (string.IsNullOrEmpty(orderBy)) return query;

            var parts = orderBy.Split(' ');
            var propertyName = parts[0].ToLower();
            var isDescending = parts.Length > 1 && parts[1].ToLower() == "desc";

            return propertyName switch
            {
                "reportcode" => isDescending ? query.OrderByDescending(m => m.ReportCode ?? "") : query.OrderBy(m => m.ReportCode ?? ""),
                "hazardcode" => isDescending ? query.OrderByDescending(m => m.HazardCode ?? "") : query.OrderBy(m => m.HazardCode ?? ""),
                "code" => isDescending ? query.OrderByDescending(m => m.Code ?? "") : query.OrderBy(m => m.Code ?? ""),
                "name" => isDescending ? query.OrderByDescending(m => m.Name ?? "") : query.OrderBy(m => m.Name ?? ""),
                "description" => isDescending ? query.OrderByDescending(m => m.Description ?? "") : query.OrderBy(m => m.Description ?? ""),
                "status" => isDescending ? query.OrderByDescending(m => m.Status.ToString()) : query.OrderBy(m => m.Status.ToString()),
                "progress" => isDescending ? query.OrderByDescending(m => m.Progress) : query.OrderBy(m => m.Progress),
                "targetdate" => isDescending ? query.OrderByDescending(m => m.TargetDate) : query.OrderBy(m => m.TargetDate),
                _ => query.OrderByDescending(m => m.CreatedDate ?? DateTime.MinValue) // Default sort
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying sorting for OrderBy: {OrderBy}", orderBy);
            return query.OrderByDescending(m => m.CreatedDate ?? DateTime.MinValue); // Fallback to default sort
        }
    }
    #endregion

    #region Mitigation Enrichment
    private async Task EnrichMitigationsWithContextFields()
    {
        try
        {
            // Group mitigations by hazard code for efficient loading
            var hazardCodes = _allMitigations.Select(m => m.HazardCode).Distinct().ToList();
            var hazardLookup = new Dictionary<string, Hazard>();

            // Load all required hazards in parallel
            var hazardTasks = hazardCodes.Where(hc => !string.IsNullOrEmpty(hc))
                .Select(async hazardCode =>
                {
                    try
                    {
                        var hazardQuery = new GetHazardByCodeQuery(new HazardID(hazardCode!));
                        var hazardResult = await _mediator.SendAsync(hazardQuery, CancellationToken.None);

                        if (hazardResult.IsSuccess && hazardResult.Value is not null)
                        {
                            return new { HazardCode = hazardCode, Hazard = (Hazard?)hazardResult.Value };
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to load hazard {HazardCode}", hazardCode);
                    }
                    return new { HazardCode = hazardCode, Hazard = (Hazard?)null };
                }).ToArray();

            var hazardResults = await Task.WhenAll(hazardTasks);

            // Build lookup dictionary
            foreach (var hazardResult in hazardResults.Where(hr => hr?.Hazard is not null))
            {
                if (hazardResult.Hazard is not null)
                {
                    hazardLookup[hazardResult.HazardCode] = hazardResult.Hazard;
                }
            }

            // Enrich mitigations
            foreach (var mitigation in _allMitigations)
            {
                var hazardCode = mitigation.HazardCode ?? "Unknown";
                var reportId = "Unknown";
                var hazardDescription = string.Empty;

                // Try to get report ID from hazard
                if (!string.IsNullOrEmpty(mitigation.HazardCode) && 
                    hazardLookup.TryGetValue(mitigation.HazardCode, out var hazard))
                {
                    reportId = hazard.ReportCode ?? "Unknown";
                    hazardDescription = hazard.Description ?? string.Empty;
                }
                else if (_contextHazard is not null)
                {
                    reportId = _contextHazard.ReportCode ?? "Unknown";
                    hazardDescription = _contextHazard.Description ?? string.Empty;
                }
                else if (!string.IsNullOrEmpty(ReportId))
                {
                    reportId = ReportId;
                }

                mitigation.HazardCode = hazardCode;
                mitigation.ReportCode = reportId;
                mitigation.HazardDescription = hazardDescription;
            }

            _logger.LogInformation("Enriched {Count} mitigations with listing context fields", _allMitigations.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error enriching mitigations with context fields");
        }
    }
    #endregion

    #region Description Dialog Methods
    private void ShowDescriptionDialog(string title, string? description)
    {
        _selectedDescriptionTitle = title;
        _selectedDescription = description ?? string.Empty;
        _showDescriptionModal = true;
    }

    private void CloseDescriptionDialog()
    {
        _showDescriptionModal = false;
        _selectedDescriptionTitle = string.Empty;
        _selectedDescription = string.Empty;
    }
    #endregion

    #region CRUD Action Methods
    private async Task ViewMitigation(Mitigation mitigation)
    {
        if (!await TryAcquireRecordLockAsync(mitigation.ReportCode, "ViewOpen").ConfigureAwait(false))
        {
            return;
        }

        try
        {
            _logger.LogInformation("Viewing mitigation: {Code}", mitigation.Code);
            _selectedMitigation = mitigation;
            _showViewDialog = true;
            StateHasChanged();
            await _notificationHelper.ShowInfoAsync($"Viewing details for mitigation {mitigation.Code}");
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("ViewFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error viewing mitigation {Code}", mitigation.Code);
            await _notificationHelper.ShowErrorAsync("Error viewing mitigation");
        }
    }

    private async Task EditMitigation(Mitigation mitigation)
    {
        if (!await TryAcquireRecordLockAsync(mitigation.ReportCode, "EditStart").ConfigureAwait(false))
        {
            return;
        }

        try
        {
            _logger.LogInformation("Editing mitigation: {Code}", mitigation.Code);
            _holdRecordLockAcrossNavigation = true;
            _navigation.NavigateToSecure($"/SMSRiskManagement/HazardMitigation/Edit/{mitigation.Code}");
            await _notificationHelper.ShowInfoAsync($"Opening mitigation editor for {mitigation.Code}");
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("EditFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error editing mitigation {Code}", mitigation.Code);
            await _notificationHelper.ShowErrorAsync("Error opening mitigation editor");
        }
    }

    private async Task QuickApproveMitigation(Mitigation mitigation)
    {
        if (!await TryAcquireRecordLockAsync(mitigation.ReportCode, "QuickApproveStart").ConfigureAwait(false))
        {
            return;
        }

        try
        {
            mitigation.Status = MitigationStatus.Approved;
            mitigation.UpdatedDate = DateTime.Now;
            mitigation.UpdatedBy = _currentUserService.UserCode;
            mitigation.ApprovedBy = _currentUserService.UserCode;  // ? FIXED: Set ApprovedBy property

            var updateCommand = new UpdateMitigationCommand(mitigation);
            var result = await _mediator.SendAsync(updateCommand, CancellationToken.None);

            if (result.IsSuccess)
            {
                    await _notificationHelper.ShowSuccessAsync($"Mitigation {mitigation.Code} approved successfully");
                await LoadInitialData();
                StateHasChanged();
            }
            else
            {
                    await _notificationHelper.ShowErrorAsync($"Failed to approve mitigation: {result.Error?.Message}");
            }
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("QuickApproveFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error quick approving mitigation {Code}", mitigation.Code);
            await _notificationHelper.ShowErrorAsync("Error approving mitigation");
        }
        finally
        {
            await ReleaseActiveRecordLockAsync("QuickApproveCompleted").ConfigureAwait(false);
        }
    }

    private async Task OpenBulkApprovalDialog()
    {
        try
        {
            var approvableMitigations = _allMitigations.Where(m => m.Status != MitigationStatus.Approved).ToList();

            if (!approvableMitigations.Any())
            {
                await _notificationHelper.ShowInfoAsync("All mitigations are already approved");
                return;
            }

            var firstReportCode = approvableMitigations.FirstOrDefault()?.ReportCode;
            if (!await TryAcquireRecordLockAsync(firstReportCode, "BulkApproveOpen").ConfigureAwait(false))
            {
                return;
            }

            _selectedMitigations = approvableMitigations;
            _showBulkApprovalDialog = true;
            StateHasChanged();

            _logger.LogInformation("Opening bulk approval dialog for {Count} mitigations", approvableMitigations.Count);
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("BulkApproveOpenFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error opening bulk approval dialog");
            await _notificationHelper.ShowErrorAsync("Error opening bulk approval dialog");
        }
    }

    private async Task CloseBulkApprovalDialog()
    {
        await ReleaseActiveRecordLockAsync("BulkApproveClosed").ConfigureAwait(false);
        _showBulkApprovalDialog = false;
        _selectedMitigations = new List<Mitigation>();
        StateHasChanged();
    }

    private async Task ProcessBulkApproval()
    {
        try
        {
            _isProcessingBulkApproval = true;
            StateHasChanged();

            var mitigationsToApprove = _selectedMitigations.ToList();
            var successCount = 0;
            var errorCount = 0;

            _logger.LogInformation("Starting bulk approval for {Count} mitigations", mitigationsToApprove.Count);

            foreach (var mitigation in mitigationsToApprove)
            {
                try
                {
                    mitigation.Status = MitigationStatus.Approved;
                    mitigation.UpdatedDate = DateTime.Now;
                    mitigation.UpdatedBy = _currentUserService.UserCode;
                    mitigation.ApprovedBy = _currentUserService.UserCode;  // ? FIXED: Set ApprovedBy property

                    var updateCommand = new UpdateMitigationCommand(mitigation);
                    var result = await _mediator.SendAsync(updateCommand, CancellationToken.None);

                    if (result.IsSuccess)
                    {
                        successCount++;
                        _logger.LogInformation("Approved mitigation: {Code}", mitigation.Code);
                    }
                    else
                    {
                        errorCount++;
                        _logger.LogError("Failed to approve mitigation {Code}: {Error}", mitigation.Code, result.Error?.Message);
                    }
                }
                catch (Exception ex)
                {
                    errorCount++;
                    _logger.LogError(ex, "Error approving mitigation {Code}", mitigation.Code);
                }
            }

            if (successCount > 0)
            {
                await _notificationHelper.ShowSuccessAsync($"Successfully approved {successCount} mitigation(s)");
            }

            if (errorCount > 0)
            {
                await _notificationHelper.ShowErrorAsync($"Failed to approve {errorCount} mitigation(s)");
            }

            await LoadInitialData();
            await CloseBulkApprovalDialog();

            _logger.LogInformation("Bulk approval completed: {SuccessCount} approved, {ErrorCount} failed",
                successCount, errorCount);
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("BulkApproveFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error processing bulk approval");
            await _notificationHelper.ShowErrorAsync("Error processing bulk approval");
        }
        finally
        {
            await ReleaseActiveRecordLockAsync("BulkApproveCompleted").ConfigureAwait(false);
            _isProcessingBulkApproval = false;
            StateHasChanged();
        }
    }

    private async Task ViewHistory(Mitigation mitigation)
    {
        try
        {
            _logger.LogInformation("Viewing mitigation history: {Code}", mitigation.Code);
            await _notificationHelper.ShowInfoAsync($"History functionality for mitigation {mitigation.Code} needs to be implemented");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error viewing mitigation history {Code}", mitigation.Code);
            await _notificationHelper.ShowErrorAsync("Error viewing mitigation history");
        }
    }

    private async Task DeleteMitigation(Mitigation mitigation)
    {
        if (!await TryAcquireRecordLockAsync(mitigation.ReportCode, "DeleteStart").ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var confirmResult = await _dialogService.Confirm(
                message: $"Are you sure you want to delete mitigation '{mitigation.Name}' ({mitigation.Code})?\n\nThis action cannot be undone.",
                title: "Confirm Deletion",
                options: new ConfirmOptions
                {
                    OkButtonText = "Yes, Delete",
                    CancelButtonText = "Cancel",
                    Width = "400px"
                });

            if (confirmResult == true)
            {
                _logger.LogInformation("Deleting mitigation: {Code}", mitigation.Code);

                var deleteCommand = new DeleteMitigationCommand(new MitigationID(mitigation.Id.Value));
                var result = await _mediator.SendAsync(deleteCommand, CancellationToken.None);

                if (result.IsSuccess)
                {
                    await _notificationHelper.ShowSuccessAsync($"Mitigation '{mitigation.Name}' deleted successfully");
                    await LoadInitialData();
                    StateHasChanged();
                }
                else
                {
                    await _notificationHelper.ShowErrorAsync($"Failed to delete mitigation: {result.Error?.Message}");
                }
            }
            else
            {
                await ReleaseActiveRecordLockAsync("DeleteCancelled").ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("DeleteFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error deleting mitigation {Code}", mitigation.Code);
            await _notificationHelper.ShowErrorAsync("Error deleting mitigation");
        }
        finally
        {
            await ReleaseActiveRecordLockAsync("DeleteCompleted").ConfigureAwait(false);
        }
    }
    #endregion
}

