using System.Linq.Expressions;

using SMS_Application.Interfaces;
using SMS_Application.Commands;
using SMS_Application.Queries;

using SMS_Domain.Entities;
using SMS_Domain.Events;
using SMS_Domain.Enums;
using SMS_Domain.Errors;
using SMS_Domain.ValueObjects;

using SMS_Shared.Configuration;
using SMS3.Configuration;

using SMS3.Components.Shared;
using SMS3.Components.Shared.UIHelpers;
using SMS3.Configuration.Extensions;
using SMS3.Hubs.Contracts;
using Microsoft.AspNetCore.Components;

namespace SMS3.Components.Pages.SMSListings;

/// <summary>
/// Investigation Listing Component - Enhanced with full CRUD operations and advanced filtering
/// Provides comprehensive data grid listing with view details, edit navigation, and delete functionality
/// </summary>
public partial class InvestigationListing : ComponentBase, IEventReceiver, IDisposable
{
    private string _basicTextStyle = "font-size:smaller;font-weight: 600";

    #region Dependencies
    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private IBaseEventBus _eventBus { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;
    [Inject] private ILogger<InvestigationListing> _logger { get; set; } = default!;

    [Inject] private NavigationManager _navigation { get; set; } = default!;
    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;
    [Inject] private ILiveUpdatesPublisher _liveUpdatesPublisher { get; set; } = default!;
    [Inject] private IRecordLockLeaseCoordinator _recordLockLeaseCoordinator { get; set; } = default!;
    [Inject] private IReportGraphLockService _reportGraphLockService { get; set; } = default!;
    #endregion

    #region Properties
    private RadzenDataGrid<Investigation>? _investigationsGrid;
    private IEnumerable<Investigation> _investigations = new List<Investigation>();
    private List<Investigation> _allInvestigations = new List<Investigation>(); // Store all investigations for client-side filtering
    private readonly Dictionary<string, string> _userCodeToFullName = new(StringComparer.OrdinalIgnoreCase);
    private int _totalCount;
    private bool _isLoading = false;
    private bool _showInvestigationNotesModal = false;
    private string _selectedInvestigationNotes = string.Empty;
    private string _selectedInvestigationId = string.Empty;
    private readonly HashSet<string> _lockedRecordKeys = new(StringComparer.OrdinalIgnoreCase);
    private string _activeRecordLockKey = string.Empty;
    private string _activeReportCode = string.Empty;
    private bool _holdRecordLockAcrossNavigation = false;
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
                if (_investigationsGrid is not null)
                {
                    await _investigationsGrid.Reload();
                }
            }

            StateHasChanged();
        });
    }

    private string BuildCurrentSessionKey()
    {
        return $"investigation-listing:{_currentUserService?.UserCode}:{GetHashCode()}";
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
            nameof(InvestigationListing),
            nameof(Investigation),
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
            nameof(InvestigationListing),
            nameof(Investigation),
            action);
    }

    private async Task PublishRecordLockAsync(string lockKey, bool isLocked, string action)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = nameof(InvestigationListing),
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action, _currentUserService?.UserCode),
            EntityType = nameof(Investigation),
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

            _logger.LogInformation("Loading investigations for listing view");

            await LoadUserDisplayMapAsync();

            var query = new GetAllInvestigationsQuery();
            var result = await _mediator.SendAsync(query, CancellationToken.None);

            if (result.IsSuccess && result.Value is not null)
            {
                _allInvestigations = result.Value.ToList(); // Store all investigations for filtering/sorting
                _investigations = _allInvestigations.Take(15).ToList(); // Initially show first page
                _totalCount = _allInvestigations.Count();
                _logger.LogInformation("Loaded {Count} investigations for listing", _totalCount);

                if (_totalCount > 0)
                {
                    await _notificationHelper.ShowSuccessAsync($"{_totalCount} investigations");
                }
                else
                {
                    await _notificationHelper.ShowInfoAsync("No investigations found");
                    _logger.LogInformation("No investigations found");
                }
            }
            else
            {
                await _notificationHelper.ShowErrorAsync("Failed to load investigations");
                _logger.LogError("Failed to load investigations: {Error}", result.Error?.Message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading investigations");
            await _notificationHelper.ShowErrorAsync($"Error loading investigations: {ex.Message}");
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }

    private async Task LoadUserDisplayMapAsync()
    {
        _userCodeToFullName.Clear();

        var usersResult = await _mediator.SendAsync(new GetAllSMSApplicationUsersQuery(), CancellationToken.None);
        if (!usersResult.IsSuccess || usersResult.Value is null)
        {
            return;
        }

        foreach (var user in usersResult.Value)
        {
            var firstName = user.FirstName?.Value?.Trim() ?? string.Empty;
            var lastName = user.LastName?.Value?.Trim() ?? string.Empty;
            var fullName = string.Join(" ", new[] { firstName, lastName }.Where(x => !string.IsNullOrWhiteSpace(x)));

            if (string.IsNullOrWhiteSpace(fullName))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(user.Code))
            {
                _userCodeToFullName[user.Code] = fullName;
            }

            var userName = user.UserName?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(userName))
            {
                _userCodeToFullName[userName] = fullName;
            }
        }
    }

    private string GetUserDisplayName(string? userCode)
    {
        if (string.IsNullOrWhiteSpace(userCode))
        {
            return SystemConstants.FlyPdxApiSource;
        }

        return _userCodeToFullName.TryGetValue(userCode, out var fullName)
            ? fullName
            : userCode;
    }

    private static string GetStatusValue(Investigation investigation)
    {
        return investigation?.Status?.Value ?? string.Empty;
    }

    private async Task ShowInvestigationNotesDialog(Investigation investigation)
    {
        if (!await TryAcquireRecordLockAsync(investigation.ReportCode, "NotesOpen").ConfigureAwait(false))
        {
            return;
        }

        _selectedInvestigationNotes = investigation?.InvestigationNotes ?? "No notes available";
        _selectedInvestigationId = investigation?.Code ?? "Unknown";
        _showInvestigationNotesModal = true;
        StateHasChanged();
    }

    private async Task CloseInvestigationNotesModal()
    {
        await ReleaseActiveRecordLockAsync("NotesClosed").ConfigureAwait(false);
        _showInvestigationNotesModal = false;
        _selectedInvestigationNotes = string.Empty;
        _selectedInvestigationId = string.Empty;
        StateHasChanged();
    }

    private async Task LoadData(LoadDataArgs args)
    {
        try
        {
            _isLoading = true;
            StateHasChanged();

            _logger.LogInformation("LoadData called with Skip: {Skip}, Top: {Top}, OrderBy: {OrderBy}, Filter: {Filter}", 
                args.Skip, args.Top, args.OrderBy, args.Filter);

            // If we don't have all investigations yet, load them first
            if (_allInvestigations is null || !_allInvestigations.Any())
            {
                _logger.LogInformation("No investigations cached, loading initial data");
                await LoadInitialData();
                return;
            }

            // Start with all investigations
            var query = _allInvestigations.AsQueryable();
            _logger.LogInformation("Starting with {Count} total investigations", query.Count());

            // Apply filtering
            if (args.Filters is not null && args.Filters.Any())
            {
                query = ApplyFiltering(query, args);
                _logger.LogInformation("After filtering: {Count} investigations", query.Count());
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
                query = query.OrderByDescending(i => i.CreatedDate ?? DateTime.MinValue);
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

            _investigations = query.ToList();

            _logger.LogInformation("Applied filtering/sorting/paging. Showing {Count} of {Total} investigations", 
                _investigations.Count(), _totalCount);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in LoadData with args: Skip={Skip}, Top={Top}, OrderBy={OrderBy}, Filters={FiltersCount}", 
                args.Skip, args.Top, args.OrderBy, args.Filters?.Count() ?? 0);
            await _notificationHelper.ShowErrorAsync($"Error loading data: {ex.Message}");
            
            // Fallback to show all data without filtering/sorting
            try
            {
                _investigations = _allInvestigations ?? new List<Investigation>();
                _totalCount = _investigations.Count();
            }
            catch (Exception fallbackEx)
            {
                _logger.LogError(fallbackEx, "Error in LoadData fallback");
                _investigations = new List<Investigation>();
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
    private IQueryable<Investigation> ApplyFiltering(IQueryable<Investigation> query, LoadDataArgs args)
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
                            query = ApplyStringFilter(query, i => i.ReportCode, filterValue, filterOperator);
                            break;
                        case "hazardcode":
                            query = ApplyStringFilter(query, i => i.HazardCode, filterValue, filterOperator);
                            break;
                        case "code":
                            query = ApplyStringFilter(query, i => i.Code, filterValue, filterOperator);
                            break;
                        case "investigationnotes":
                            query = ApplyStringFilter(query, i => i.InvestigationNotes, filterValue, filterOperator);
                            break;
                        case "assignedinvestigatorid":
                            query = ApplyStringFilter(query, i => i.AssignedInvestigatorId, filterValue, filterOperator);
                            break;
                        case "createdby":
                            query = ApplyStringFilter(query, i => i.CreatedBy, filterValue, filterOperator);
                            break;
                        case "status":
                            query = ApplyEnumFilter(query, i => i.Status.Value, filterValue, filterOperator);
                            break;
                        case "completeddate":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var completedDateValue))
                            {
                                query = ApplyDateFilter(query, i => i.CompletedDate, completedDateValue, filterOperator);
                            }
                            break;
                        case "createddate":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var createdDateValue))
                            {
                                query = ApplyDateFilter(query, i => i.CreatedDate, createdDateValue, filterOperator);
                            }
                            break;
                        case "decisiondate":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var decisionDateValue))
                            {
                                query = ApplyDateFilter(query, i => i.DecisionDate, decisionDateValue, filterOperator);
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
    private IQueryable<Investigation> ApplyStringFilter(IQueryable<Investigation> query, Expression<Func<Investigation, string?>> propertySelector, string filterValue, FilterOperator filterOperator)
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

    /// <summary>
    /// Apply enum-based filtering (for Status, etc.)
    /// </summary>
    private IQueryable<Investigation> ApplyEnumFilter(IQueryable<Investigation> query, Expression<Func<Investigation, string?>> propertySelector, string filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower() == filterValue)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => string.IsNullOrEmpty(value) || value.ToLower() != filterValue)),
            FilterOperator.Contains => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().Contains(filterValue))),
            _ => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower() == filterValue))
        };
    }

    /// <summary>
    /// Apply date-based filtering with different operators
    /// </summary>
    private IQueryable<Investigation> ApplyDateFilter(IQueryable<Investigation> query, Expression<Func<Investigation, DateTime?>> propertySelector, DateTime filterValue, FilterOperator filterOperator)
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
    /// Combine property selector with condition expression
    /// </summary>
    private Expression<Func<Investigation, bool>> CombineExpressions<T>(Expression<Func<Investigation, T>> propertySelector, Expression<Func<T, bool>> condition)
    {
        var parameter = propertySelector.Parameters[0];
        var property = propertySelector.Body;
        var conditionBody = condition.Body;
        var conditionParameter = condition.Parameters[0];

        // Replace the condition parameter with the property expression
        var visitor = new ParameterReplacementVisitor(conditionParameter, property);
        var newConditionBody = visitor.Visit(conditionBody);

        return Expression.Lambda<Func<Investigation, bool>>(newConditionBody, parameter);
    }

    /// <summary>
    /// Apply sorting based on OrderBy parameter from Radzen DataGrid
    /// </summary>
    private IQueryable<Investigation> ApplySorting(IQueryable<Investigation> query, string orderBy)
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
                "reportcode" => isDescending ? query.OrderByDescending(i => i.ReportCode ?? "") : query.OrderBy(i => i.ReportCode ?? ""),
                "hazardcode" => isDescending ? query.OrderByDescending(i => i.HazardCode ?? "") : query.OrderBy(i => i.HazardCode ?? ""),
                "code" => isDescending ? query.OrderByDescending(i => i.Code ?? "") : query.OrderBy(i => i.Code ?? ""),
                "investigationnotes" => isDescending ? query.OrderByDescending(i => i.InvestigationNotes ?? "") : query.OrderBy(i => i.InvestigationNotes ?? ""),
                "assignedinvestigatorid" => isDescending ? query.OrderByDescending(i => i.AssignedInvestigatorId ?? "") : query.OrderBy(i => i.AssignedInvestigatorId ?? ""),
                "createdby" => isDescending ? query.OrderByDescending(i => i.CreatedBy ?? "") : query.OrderBy(i => i.CreatedBy ?? ""),
                "status" => isDescending ? query.OrderByDescending(i => i.Status.Value) : query.OrderBy(i => i.Status.Value),
                "completeddate" => isDescending ? query.OrderByDescending(i => i.CompletedDate) : query.OrderBy(i => i.CompletedDate),
                "createddate" => isDescending ? query.OrderByDescending(i => i.CreatedDate) : query.OrderBy(i => i.CreatedDate),
                "updateddate" => isDescending ? query.OrderByDescending(i => i.UpdatedDate) : query.OrderBy(i => i.UpdatedDate),
                "decisiondate" => isDescending ? query.OrderByDescending(i => i.DecisionDate) : query.OrderBy(i => i.DecisionDate),
                _ => query.OrderByDescending(i => i.CreatedDate ?? DateTime.MinValue) // Default sort with null handling
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying sorting for OrderBy: {OrderBy}", orderBy);
            return query.OrderByDescending(i => i.CreatedDate ?? DateTime.MinValue); // Fallback to default sort
        }
    }
    #endregion

    #region Action Methods - Enhanced with better error handling
    private void ShowActions(Investigation investigation)
    {
        _logger.LogInformation("Actions requested for investigation: {Code}", investigation.Code);
    }

    private async Task ViewInvestigation(Investigation investigation)
    {
        try
        {
            if (investigation is null) return;

            if (!await TryAcquireRecordLockAsync(investigation.ReportCode, "ViewStart").ConfigureAwait(false))
            {
                return;
            }

            // Navigate to Investigation with HazardCode if available
            var navigationUrl = string.IsNullOrWhiteSpace(investigation.HazardCode)
                ? $"/SMSRiskManagement/Investigations/{investigation.Code}"
                : $"/SMSRiskManagement/Investigations/{investigation.Code}/{investigation.HazardCode}";

            _logger.LogInformation("Navigating to investigation: {Code} with URL: {Url}", investigation.Code, navigationUrl);
            _holdRecordLockAcrossNavigation = true;
            _navigation.NavigateToSecure(navigationUrl);
            await _notificationHelper.ShowInfoAsync($"Opening investigation {investigation.Code}");
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("ViewFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error viewing investigation {Code}", investigation?.Code);
            await _notificationHelper.ShowErrorAsync("Error opening investigation");
        }
    }

    private async Task EditInvestigation(Investigation investigation)
    {
        try
        {
            if (investigation is null) return;

            if (!await TryAcquireRecordLockAsync(investigation.ReportCode, "EditStart").ConfigureAwait(false))
            {
                return;
            }

            // Navigate to Investigation edit mode with HazardCode if available
            var navigationUrl = string.IsNullOrWhiteSpace(investigation.HazardCode)
                ? $"/SMSRiskManagement/Investigations/{investigation.Code}"
                : $"/SMSRiskManagement/Investigations/{investigation.Code}/{investigation.HazardCode}";

            _logger.LogInformation("Navigating to edit investigation: {Code} with URL: {Url}", investigation.Code, navigationUrl);
            _holdRecordLockAcrossNavigation = true;
            _navigation.NavigateToSecure(navigationUrl);
            await _notificationHelper.ShowInfoAsync($"Opening investigation editor for {investigation.Code}");
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("EditFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error editing investigation {Code}", investigation?.Code);
            await _notificationHelper.ShowErrorAsync("Error opening investigation editor");
        }
    }
    #endregion
}
