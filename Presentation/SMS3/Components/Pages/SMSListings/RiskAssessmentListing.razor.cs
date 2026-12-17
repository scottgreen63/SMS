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

namespace SMS3.Components.Pages.SMSListings;

/// <summary>
/// Risk Assessment Listing Component - Enhanced with full CRUD operations and advanced filtering
/// Provides comprehensive data grid listing with view details, edit navigation, and delete functionality
/// </summary>
public partial class RiskAssessmentListing : ComponentBase, IEventReceiver, IDisposable
{
    private sealed class AssessmentValidationSnapshot
    {
        public int RequiredSteps { get; init; }
        public int ValidatedSteps { get; init; }
        public int ProgressPercent { get; init; }
        public bool IsCompletionState { get; init; }
        public bool IsFullyValidated => ValidatedSteps >= RequiredSteps && IsCompletionState;
        public string Summary { get; init; } = string.Empty;
    }

    private string _basicTextStyle = "font-size:smaller;font-weight: 600";

    #region Dependencies
    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private ILogger<RiskAssessmentListing> _logger { get; set; } = default!;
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
    private RadzenDataGrid<RiskAssessment>? _assessmentsGrid;
    private IEnumerable<RiskAssessment> _assessments = new List<RiskAssessment>();
    private List<RiskAssessment> _allAssessments = new List<RiskAssessment>(); // Store all assessments for client-side filtering
    private HashSet<string> _riskRegistryOnlyReportCodes = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, AssessmentValidationSnapshot> _assessmentValidationStatus = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _userCodeToFullName = new(StringComparer.OrdinalIgnoreCase);
    private int _totalCount;
    private bool _isLoading = false;
    private bool _showViewDialog = false;
    private RiskAssessment? _selectedAssessment = null;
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
                if (_assessmentsGrid is not null)
                {
                    await _assessmentsGrid.Reload();
                }
            }

            StateHasChanged();
        });
    }

    private string BuildCurrentSessionKey()
    {
        return $"risk-assessment-listing:{_currentUserService?.UserCode}:{GetHashCode()}";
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
            nameof(RiskAssessmentListing),
            nameof(RiskAssessment),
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
            nameof(RiskAssessmentListing),
            nameof(RiskAssessment),
            action);
    }

    private async Task PublishRecordLockAsync(string lockKey, bool isLocked, string action)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = nameof(RiskAssessmentListing),
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action, _currentUserService?.UserCode),
            EntityType = nameof(RiskAssessment),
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

            _logger.LogInformation("Loading risk assessments for listing view");

            await LoadUserDisplayMapAsync();

            var query = new GetAllRiskAssessmentsQuery();
            var result = await _mediator.SendAsync(query, CancellationToken.None);

            var reportsQuery = new GetAllReportsQuery();
            var reportsResult = await _mediator.SendAsync(reportsQuery, CancellationToken.None);
            if (reportsResult.IsSuccess && reportsResult.Value is not null)
            {
                _riskRegistryOnlyReportCodes = reportsResult.Value
                    .Where(r => IsRiskRegistryOnlyStatus(r.Status))
                    .Select(r => (r.Code ?? string.Empty).Trim())
                    .Where(code => !string.IsNullOrWhiteSpace(code))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                _riskRegistryOnlyReportCodes.Clear();
            }

            if (result.IsSuccess && result.Value is not null)
            {
                _allAssessments = result.Value.ToList(); // Ensure it's a concrete list
                await LoadAssessmentValidationStatusAsync(_allAssessments);
                _assessments = _allAssessments.Take(15).ToList(); // Initially show first page
                _totalCount = _allAssessments.Count();
                _logger.LogInformation("Loaded {Count} risk assessments for listing", _totalCount);

                // Only show success notification if we have data
                if (_totalCount > 0)
                {
                    await _notificationHelper.ShowSuccessAsync($"{_totalCount} risk assessments");
                }

                else
                {
                    await _notificationHelper.ShowInfoAsync("No risk assessments found");
                }
            }
            else
            {
                // Initialize with empty lists to prevent null reference issues
                _allAssessments = new List<RiskAssessment>();
                _assessments = _allAssessments;
                _assessmentValidationStatus.Clear();
                _totalCount = 0;
                
                await _notificationHelper.ShowErrorAsync("Failed to load risk assessments");
                _logger.LogError("Failed to load risk assessments: {Error}", result.Error?.Message);
            }
        }
        catch (Exception ex)
        {
            // Ensure we always have valid collections even if an error occurs
            _allAssessments = new List<RiskAssessment>();
            _assessments = _allAssessments;
            _assessmentValidationStatus.Clear();
            _totalCount = 0;
            
            _logger.LogError(ex, "Error loading risk assessments");
            await _notificationHelper.ShowErrorAsync($"Error loading risk assessments: {ex.Message}");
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
            if (string.IsNullOrWhiteSpace(user.Code))
            {
                continue;
            }

            var firstName = user.FirstName?.Value?.Trim() ?? string.Empty;
            var lastName = user.LastName?.Value?.Trim() ?? string.Empty;
            var fullName = string.Join(" ", new[] { firstName, lastName }.Where(x => !string.IsNullOrWhiteSpace(x)));

            if (!string.IsNullOrWhiteSpace(fullName))
            {
                _userCodeToFullName[user.Code] = fullName;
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

    private bool IsRiskRegistryOnlyAssessment(RiskAssessment assessment)
    {
        // Primary source of truth: persisted assessment typing
        if (assessment.AssessmentType == RiskAssessmentType.RiskRegistryOnly)
        {
            // Keep category check explicit so the listing logic stays aligned with model intent.
            return assessment.RiskAssessmentCategory == RiskAssessmentCategory.Technical;
        }

        // Backward-compatibility fallback: older records may only be inferred from report status.
        var reportCode = assessment.ReportCode?.Trim();
        return !string.IsNullOrWhiteSpace(reportCode) && _riskRegistryOnlyReportCodes.Contains(reportCode);
    }

    private async Task LoadAssessmentValidationStatusAsync(List<RiskAssessment> riskAssessments)
    {
        try
        {
            var hazardsResult = await _mediator.SendAsync(new GetAllHazardsQuery(), CancellationToken.None);
            var analysisResult = await _mediator.SendAsync(new GetAllRiskAnalysisQuery(), CancellationToken.None);
            var panelsResult = await _mediator.SendAsync(new GetAllScoringPanelsQuery(), CancellationToken.None);
            var mitigationsResult = await _mediator.SendAsync(new GetAllMitigationsQuery(), CancellationToken.None);

            var allHazards = hazardsResult.IsSuccess && hazardsResult.Value is not null
                ? hazardsResult.Value
                : new List<Hazard>();

            var allAnalyses = analysisResult.IsSuccess && analysisResult.Value is not null
                ? analysisResult.Value
                : new List<RiskAnalysis>();

            var allPanels = panelsResult.IsSuccess && panelsResult.Value is not null
                ? panelsResult.Value
                : new List<ScoringPanel>();

            var allMitigations = mitigationsResult.IsSuccess && mitigationsResult.Value is not null
                ? mitigationsResult.Value
                : new List<Mitigation>();

            var map = new Dictionary<string, AssessmentValidationSnapshot>(StringComparer.OrdinalIgnoreCase);

            foreach (var assessment in riskAssessments)
            {
                var code = assessment.Code?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(code))
                {
                    continue;
                }

                if (IsRiskRegistryOnlyAssessment(assessment))
                {
                    var rrOnlyScored = IsRiskRegistryOnlyScored(assessment, allHazards, allPanels);
                    map[code] = new AssessmentValidationSnapshot
                    {
                        RequiredSteps = 1,
                        ValidatedSteps = rrOnlyScored ? 1 : 0,
                        ProgressPercent = rrOnlyScored ? 100 : 0,
                        IsCompletionState = rrOnlyScored,
                        Summary = rrOnlyScored
                            ? "Risk Registry Only: hazard scored (initial + residual)"
                            : "Risk Registry Only: hazard scoring incomplete"
                    };

                    continue;
                }

                var requiredSteps = 5;

                var step1Valid = IsStep1Valid(assessment);
                var step2Valid = IsStep2Valid(assessment);
                var step3Valid = IsStep3Valid(assessment, allAnalyses);
                var step4Valid = IsStep4Valid(assessment, allPanels);
                var step5Valid = requiredSteps == 5 && IsStep5Valid(assessment, allAnalyses, allMitigations, allPanels);

                var validatedSteps = 0;
                if (step1Valid) validatedSteps++;
                if (step2Valid) validatedSteps++;
                if (step3Valid) validatedSteps++;
                if (step4Valid) validatedSteps++;
                if (requiredSteps == 5 && step5Valid) validatedSteps++;

                var progressPercent = requiredSteps > 0
                    ? (int)Math.Round((double)validatedSteps / requiredSteps * 100)
                    : 0;

                var isCompletionState = assessment.Status == RiskAssessmentStatus.AssessmentComplete
                    || assessment.Stage == RiskAssessmentStage.Completed;

                map[code] = new AssessmentValidationSnapshot
                {
                    RequiredSteps = requiredSteps,
                    ValidatedSteps = validatedSteps,
                    ProgressPercent = progressPercent,
                    IsCompletionState = isCompletionState,
                    Summary = isCompletionState
                        ? $"Validated {validatedSteps}/{requiredSteps} steps"
                        : $"Validated {validatedSteps}/{requiredSteps} steps (not completed)"
                };
            }

            _assessmentValidationStatus = map;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to compute detailed validation status; using fallback progress indicators");
            _assessmentValidationStatus.Clear();
        }
    }

    private static bool IsRiskRegistryOnlyScored(RiskAssessment assessment, IEnumerable<Hazard> allHazards, IEnumerable<ScoringPanel> allPanels)
    {
        var assessmentCode = assessment.Code?.Trim();
        var hazardCode = assessment.HazardCode?.Trim();

        if (string.IsNullOrWhiteSpace(hazardCode))
        {
            hazardCode = assessment.PrimaryHazardId?.Trim();
        }

        if (string.IsNullOrWhiteSpace(hazardCode))
        {
            return false;
        }

        var primaryHazard = allHazards.FirstOrDefault(h =>
            string.Equals(h.Code?.Trim(), hazardCode, StringComparison.OrdinalIgnoreCase));

        if (primaryHazard is null)
        {
            return false;
        }

        var hazardScored = primaryHazard.InitialAverageScore.HasValue
            && primaryHazard.InitialAverageScore.Value > 0;

        if (hazardScored)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(assessmentCode))
        {
            return false;
        }

        return allPanels.Any(p =>
            string.Equals(p.RiskAssessmentCode?.Trim(), assessmentCode, StringComparison.OrdinalIgnoreCase)
            && p.InitialLikelihood.HasValue && p.InitialLikelihood.Value > 0
            && p.InitialSeverity.HasValue && p.InitialSeverity.Value > 0
            && p.InitialScore.HasValue && p.InitialScore.Value > 0);
    }

    private AssessmentValidationSnapshot GetValidationSnapshot(RiskAssessment assessment)
    {
        var code = assessment.Code?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(code) && _assessmentValidationStatus.TryGetValue(code, out var snapshot))
        {
            return snapshot;
        }

        var isRiskRegistryOnly = IsRiskRegistryOnlyAssessment(assessment);
        var required = isRiskRegistryOnly ? 1 : 5;
        var fallbackValidated = isRiskRegistryOnly
            ? ((assessment.Status == RiskAssessmentStatus.AssessmentComplete || assessment.Stage == RiskAssessmentStage.Completed) ? 1 : 0)
            : Math.Clamp(assessment.CurrentStep, 0, required);
        var fallbackPercent = required > 0 ? (int)Math.Round((double)fallbackValidated / required * 100) : 0;
        var isCompletionState = isRiskRegistryOnly
            ? fallbackValidated >= required
            : assessment.Status == RiskAssessmentStatus.AssessmentComplete || assessment.Stage == RiskAssessmentStage.Completed;

        return new AssessmentValidationSnapshot
        {
            RequiredSteps = required,
            ValidatedSteps = fallbackValidated,
            ProgressPercent = fallbackPercent,
            IsCompletionState = isCompletionState,
            Summary = isCompletionState
                ? $"Estimated {fallbackValidated}/{required} (fallback)"
                : $"Estimated {fallbackValidated}/{required} (fallback, not completed)"
        };
    }

    private static bool IsStep1Valid(RiskAssessment assessment)
    {
        var step1Fields = new[]
        {
            assessment.LeadAssessorId,
            assessment.SystemDescription,
            assessment.SystemBoundaries,
            assessment.SystemPurpose,
            assessment.FiveMPersonnel,
            assessment.FiveMEquipment,
            assessment.FiveMProcedures,
            assessment.FiveMResources,
            assessment.FiveMPhysicalEnvironment,
            assessment.FiveMOperationalEnvironment
        };

        var completeCount = step1Fields.Count(v => !string.IsNullOrWhiteSpace(v) && v.Trim().Length >= 10);
        return completeCount >= 4;
    }

    private static bool IsStep2Valid(RiskAssessment assessment)
    {
        return assessment.IdentifiedHazardIds.Any(id => !string.IsNullOrWhiteSpace(id))
            || !string.IsNullOrWhiteSpace(assessment.HazardCode);
    }

    private static bool IsStep3Valid(RiskAssessment assessment, IEnumerable<RiskAnalysis> allAnalyses)
    {
        var code = assessment.Code?.Trim();
        if (string.IsNullOrWhiteSpace(code)) return false;

        return allAnalyses.Any(a =>
            string.Equals(a.RiskAssessmentCode?.Trim(), code, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(a.InitialWorstCredibleOutcome)
            && a.InitialWorstCredibleOutcome.Trim().Length >= 10
            && !string.IsNullOrWhiteSpace(a.InitialRootCause)
            && a.InitialRootCause.Trim().Length >= 10
            && !string.IsNullOrWhiteSpace(a.InitialAdditionalComments)
            && a.InitialAdditionalComments.Trim().Length >= 10);
    }

    private static bool IsStep4Valid(RiskAssessment assessment, IEnumerable<ScoringPanel> allPanels)
    {
        var code = assessment.Code?.Trim();
        if (string.IsNullOrWhiteSpace(code)) return false;

        return allPanels.Any(p =>
            string.Equals(p.RiskAssessmentCode?.Trim(), code, StringComparison.OrdinalIgnoreCase)
            && p.InitialLikelihood.HasValue && p.InitialLikelihood.Value > 0
            && p.InitialSeverity.HasValue && p.InitialSeverity.Value > 0
            && p.InitialScore.HasValue && p.InitialScore.Value > 0);
    }

    private static bool IsStep5Valid(
        RiskAssessment assessment,
        IEnumerable<RiskAnalysis> allAnalyses,
        IEnumerable<Mitigation> allMitigations,
        IEnumerable<ScoringPanel> allPanels)
    {
        var code = assessment.Code?.Trim();
        if (string.IsNullOrWhiteSpace(code)) return false;

        var residualAnalysesByHazard = allAnalyses
            .Where(a =>
                string.Equals(a.RiskAssessmentCode?.Trim(), code, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(a.HazardCode)
                && !string.IsNullOrWhiteSpace(a.ResidualWorstCredibleOutcome)
                && a.ResidualWorstCredibleOutcome.Trim().Length >= 10
                && !string.IsNullOrWhiteSpace(a.ResidualRootCause)
                && a.ResidualRootCause.Trim().Length >= 10
                && !string.IsNullOrWhiteSpace(a.ResidualAdditionalComments)
                && a.ResidualAdditionalComments.Trim().Length >= 10)
            .Select(a => a.HazardCode!.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var mitigationsByHazard = allMitigations
            .Where(m =>
                string.Equals(m.RiskAssessmentCode?.Trim(), code, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(m.HazardCode))
            .Select(m => m.HazardCode.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var residualScoringByHazard = allPanels
            .Where(p =>
                string.Equals(p.RiskAssessmentCode?.Trim(), code, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(p.HazardCode)
                && p.ResidualLikelihood.HasValue && p.ResidualLikelihood.Value > 0
                && p.ResidualSeverity.HasValue && p.ResidualSeverity.Value > 0
                && p.ResidualScore.HasValue && p.ResidualScore.Value > 0)
            .Select(p => p.HazardCode!.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var hazardScope = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(assessment.HazardCode))
        {
            hazardScope.Add(assessment.HazardCode.Trim());
        }

        foreach (var hazardCode in mitigationsByHazard)
        {
            hazardScope.Add(hazardCode);
        }

        foreach (var hazardCode in residualAnalysesByHazard)
        {
            hazardScope.Add(hazardCode);
        }

        foreach (var hazardCode in residualScoringByHazard)
        {
            hazardScope.Add(hazardCode);
        }

        if (hazardScope.Count == 0)
        {
            return false;
        }

        // PER HAZARD rule: each hazard in the assessment scope must have
        // mitigation + residual analysis + residual scoring.
        return hazardScope.All(hazardCode =>
            mitigationsByHazard.Contains(hazardCode)
            && residualAnalysesByHazard.Contains(hazardCode)
            && residualScoringByHazard.Contains(hazardCode));
    }

    private static bool IsRiskRegistryOnlyStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return false;
        }

        var normalizedStatus = status.Trim();
        return string.Equals(normalizedStatus, ReportStatus.RiskRegistryOnly, StringComparison.OrdinalIgnoreCase)
               || string.Equals(normalizedStatus, "RISK_REGISTRY_ONLY", StringComparison.OrdinalIgnoreCase);
    }

    private async Task LoadData(LoadDataArgs args)
    {
        try
        {
            _isLoading = true;
            StateHasChanged();

            _logger.LogInformation("LoadData called with Skip: {Skip}, Top: {Top}, OrderBy: {OrderBy}, Filter: {Filter}", 
                args.Skip, args.Top, args.OrderBy, args.Filter);

            // If we don't have all assessments yet, load them first
            if (_allAssessments is null || !_allAssessments.Any())
            {
                _logger.LogInformation("No assessments cached, loading initial data");
                await LoadInitialData();
                return;
            }

            // Start with all assessments
            var query = _allAssessments.AsQueryable();
            _logger.LogInformation("Starting with {Count} total assessments", query.Count());

            // Apply filtering
            if (!string.IsNullOrEmpty(args.Filter))
            {
                _logger.LogInformation("Applying filter: {Filter}", args.Filter);
                query = ApplyFiltering(query, args);
                _logger.LogInformation("After filtering: {Count} assessments", query.Count());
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
                query = query.OrderByDescending(a => a.CreatedDate ?? DateTime.MinValue);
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

            _assessments = query.ToList();

            _logger.LogInformation("Applied filtering/sorting/paging. Showing {Count} of {Total} assessments", 
                _assessments.Count(), _totalCount);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in LoadData with args: Skip={Skip}, Top={Top}, OrderBy={OrderBy}, Filters={FiltersCount}", 
                args.Skip, args.Top, args.OrderBy, args.Filters?.Count() ?? 0);
            await _notificationHelper.ShowErrorAsync($"Error loading data: {ex.Message}");
            
            // Fallback to show all data without filtering/sorting
            try
            {
                _assessments = _allAssessments ?? new List<RiskAssessment>();
                _totalCount = _assessments.Count();
            }
            catch (Exception fallbackEx)
            {
                _logger.LogError(fallbackEx, "Error in LoadData fallback");
                _assessments = new List<RiskAssessment>();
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
    private IQueryable<RiskAssessment> ApplyFiltering(IQueryable<RiskAssessment> query, LoadDataArgs args)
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
                            query = ApplyStringFilter(query, a => a.ReportCode, filterValue, filterOperator);
                            break;
                        case "code":
                            query = ApplyStringFilter(query, a => a.Code, filterValue, filterOperator);
                            break;
                        case "name":
                            query = ApplyStringFilter(query, a => a.Name, filterValue, filterOperator);
                            break;
                        case "description":
                            query = ApplyStringFilter(query, a => a.Description, filterValue, filterOperator);
                            break;
                        case "hazardcode":
                            query = ApplyStringFilter(query, a => a.HazardCode, filterValue, filterOperator);
                            break;
                        case "leadassessorid":
                            query = ApplyStringFilter(query, a => a.LeadAssessorId, filterValue, filterOperator);
                            break;
                        case "status":
                            query = ApplyEnumFilter(query, a => a.Status.ToString(), filterValue, filterOperator);
                            break;
                        case "stage":
                            query = ApplyEnumFilter(query, a => a.Stage.ToString(), filterValue, filterOperator);
                            break;
                        case "assessmenttype":
                            query = ApplyEnumFilter(query, a => a.AssessmentType.ToString(), filterValue, filterOperator);
                            break;
                        case "riskassessmentcategory":
                            query = ApplyEnumFilter(query, a => a.RiskAssessmentCategory.ToString(), filterValue, filterOperator);
                            break;
                        case "currentstep":
                            if (int.TryParse(filter.FilterValue?.ToString(), out var stepValue))
                            {
                                query = ApplyNumericFilter(query, a => a.CurrentStep, stepValue, filterOperator);
                            }
                            break;
                        case "completeddate":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var dateValue))
                            {
                                query = ApplyDateFilter(query, a => a.CompletedDate, dateValue, filterOperator);
                            }
                            break;
                        case "createddate":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var createdDateValue))
                            {
                                query = ApplyDateFilter(query, a => a.CreatedDate, createdDateValue, filterOperator);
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
    private IQueryable<RiskAssessment> ApplyStringFilter(IQueryable<RiskAssessment> query, Expression<Func<RiskAssessment, string?>> propertySelector, string filterValue, FilterOperator filterOperator)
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
    /// Apply enum-based filtering (for Status, Stage, etc.)
    /// </summary>
    private IQueryable<RiskAssessment> ApplyEnumFilter(IQueryable<RiskAssessment> query, Expression<Func<RiskAssessment, string?>> propertySelector, string filterValue, FilterOperator filterOperator)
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
    /// Apply numeric filtering (for CurrentStep, etc.)
    /// </summary>
    private IQueryable<RiskAssessment> ApplyNumericFilter(IQueryable<RiskAssessment> query, Expression<Func<RiskAssessment, int>> propertySelector, int filterValue, FilterOperator filterOperator)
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

    /// <summary>
    /// Apply date-based filtering with different operators
    /// </summary>
    private IQueryable<RiskAssessment> ApplyDateFilter(IQueryable<RiskAssessment> query, Expression<Func<RiskAssessment, DateTime?>> propertySelector, DateTime filterValue, FilterOperator filterOperator)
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
    private Expression<Func<RiskAssessment, bool>> CombineExpressions<T>(Expression<Func<RiskAssessment, T>> propertySelector, Expression<Func<T, bool>> condition)
    {
        var parameter = propertySelector.Parameters[0];
        var property = propertySelector.Body;
        var conditionBody = condition.Body;
        var conditionParameter = condition.Parameters[0];

        // Replace the condition parameter with the property expression
        var visitor = new ParameterReplacementVisitor(conditionParameter, property);
        var newConditionBody = visitor.Visit(conditionBody);

        return Expression.Lambda<Func<RiskAssessment, bool>>(newConditionBody, parameter);
    }

    /// <summary>
    /// Apply sorting based on OrderBy parameter from Radzen DataGrid
    /// </summary>
    private IQueryable<RiskAssessment> ApplySorting(IQueryable<RiskAssessment> query, string orderBy)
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
                "reportcode" => isDescending ? query.OrderByDescending(a => a.ReportCode ?? "") : query.OrderBy(a => a.ReportCode ?? ""),
                "code" => isDescending ? query.OrderByDescending(a => a.Code ?? "") : query.OrderBy(a => a.Code ?? ""),
                "name" => isDescending ? query.OrderByDescending(a => a.Name ?? "") : query.OrderBy(a => a.Name ?? ""),
                "hazardcode" => isDescending ? query.OrderByDescending(a => a.HazardCode ?? "") : query.OrderBy(a => a.HazardCode ?? ""),
                "leadassessorid" => isDescending ? query.OrderByDescending(a => a.LeadAssessorId ?? "") : query.OrderBy(a => a.LeadAssessorId ?? ""),
                "status" => isDescending ? query.OrderByDescending(a => a.Status.ToString()) : query.OrderBy(a => a.Status.ToString()),
                "stage" => isDescending ? query.OrderByDescending(a => a.Stage.ToString()) : query.OrderBy(a => a.Stage.ToString()),
                "assessmenttype" => isDescending ? query.OrderByDescending(a => a.AssessmentType.ToString()) : query.OrderBy(a => a.AssessmentType.ToString()),
                "riskassessmentcategory" => isDescending ? query.OrderByDescending(a => a.RiskAssessmentCategory.ToString()) : query.OrderBy(a => a.RiskAssessmentCategory.ToString()),
                "currentstep" => isDescending ? query.OrderByDescending(a => a.CurrentStep) : query.OrderBy(a => a.CurrentStep),
                "completeddate" => isDescending ? query.OrderByDescending(a => a.CompletedDate) : query.OrderBy(a => a.CompletedDate),
                "createddate" => isDescending ? query.OrderByDescending(a => a.CreatedDate) : query.OrderBy(a => a.CreatedDate),
                "updateddate" => isDescending ? query.OrderByDescending(a => a.UpdatedDate) : query.OrderBy(a => a.UpdatedDate),
                _ => query.OrderByDescending(a => a.CreatedDate ?? DateTime.MinValue) // Default sort with null handling
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying sorting for OrderBy: {OrderBy}", orderBy);
            return query.OrderByDescending(a => a.CreatedDate ?? DateTime.MinValue); // Fallback to default sort
        }
    }
    #endregion

    #region Helper Methods - Keep existing functionality but improved
    private static Expression<Func<RiskAssessment, object>> GetPropertyExpression(string propertyName)
    {
        var parameter = Expression.Parameter(typeof(RiskAssessment), "x");
        var property = Expression.Property(parameter, propertyName);
        var conversion = Expression.Convert(property, typeof(object));
        return Expression.Lambda<Func<RiskAssessment, object>>(conversion, parameter);
    }

    private BadgeStyle GetStatusBadgeStyle(string status)
    {
        return status switch
        {
            "Completed" => BadgeStyle.Success,
            "InProgress" => BadgeStyle.Info,
            "Approved" => BadgeStyle.Primary,
            "OnHold" => BadgeStyle.Warning,
            "Cancelled" => BadgeStyle.Danger,
            "Draft" => BadgeStyle.Secondary,
            _ => BadgeStyle.Secondary
        };
    }
    #endregion

    #region CRUD Action Methods - Enhanced with better error handling

    private async Task ViewAssessment(RiskAssessment assessment)
    {
        if (!await TryAcquireRecordLockAsync(assessment.ReportCode, "ViewOpen").ConfigureAwait(false))
        {
            return;
        }

        try
        {
            _logger.LogInformation("Viewing risk assessment: {Code}", assessment.Code);
            _selectedAssessment = assessment;
            _showViewDialog = true;
            StateHasChanged();
            await _notificationHelper.ShowInfoAsync($"Viewing details for assessment {assessment.Code}");
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("ViewFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error viewing risk assessment {Code}", assessment.Code);
            await _notificationHelper.ShowErrorAsync("Error viewing risk assessment");
        }
    }

    private async Task EditAssessment(RiskAssessment assessment)
    {
        if (!await TryAcquireRecordLockAsync(assessment.ReportCode, "EditStart").ConfigureAwait(false))
        {
            return;
        }

        try
        {
            _logger.LogInformation("Editing risk assessment: {Code}", assessment.Code);
            await NavigateToTechnicalAssessment(assessment);
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("EditFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error editing risk assessment {Code}", assessment.Code);
            await _notificationHelper.ShowErrorAsync("Error opening risk assessment editor");
        }
    }

    private async Task OnEditAssessmentFromDialog()
    {
        if (_selectedAssessment is null)
        {
            return;
        }

        await ReleaseActiveRecordLockAsync("ViewClosedForEdit").ConfigureAwait(false);
        _showViewDialog = false;
        await EditAssessment(_selectedAssessment);
    }

    private async Task CloseAssessmentViewDialogAsync()
    {
        await ReleaseActiveRecordLockAsync("ViewClosed").ConfigureAwait(false);
        _showViewDialog = false;
        _selectedAssessment = null;
        StateHasChanged();
    }
    
    private async Task NavigateToTechnicalAssessment(RiskAssessment assessment)
    {
        try
        {
            // ? PROPER WAY: Get ReportCode via HazardCode using CQRS
            var reportCode = await GetReportCodeFromAssessmentAsync(assessment);

            if (string.IsNullOrEmpty(reportCode))
            {
                await ReleaseActiveRecordLockAsync("EditMissingReportCode").ConfigureAwait(false);
                _logger.LogWarning("Could not determine ReportCode for assessment {AssessmentCode}", assessment.Code);
                await _notificationHelper.ShowErrorAsync("Could not determine report code for this assessment");
                return;
            }

            var isRiskRegistryOnly = IsRiskRegistryOnlyAssessment(assessment);
            var targetStep = ResolveAssessmentEditStep(assessment, isRiskRegistryOnly);

            var navigationUrl = $"/SMSRiskManagement/TechnicalAssessment/{reportCode}/{assessment.HazardCode}/{targetStep}?returnTo=risk-assessment-listing";

            _logger.LogInformation("Navigating to Technical Assessment: {Url}", navigationUrl);
            _holdRecordLockAcrossNavigation = true;
            _navigation.NavigateToSecure(navigationUrl);
            await _notificationHelper.ShowInfoAsync($"Opening technical assessment for {assessment.Code}");
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("EditNavigationFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error navigating to Technical Assessment for {AssessmentCode}", assessment.Code);
            await _notificationHelper.ShowErrorAsync("Failed to navigate to Technical Assessment");
        }
    }

    private static int ResolveAssessmentEditStep(RiskAssessment assessment, bool isRiskRegistryOnly)
    {
        if (isRiskRegistryOnly)
        {
            return 4;
        }

        if (assessment.Status == RiskAssessmentStatus.AssessmentComplete)
        {
            return 1;
        }

        return Math.Clamp(assessment.CurrentStep, 1, 5);
    }

    private async Task<string?> GetReportCodeFromAssessmentAsync(RiskAssessment assessment)
    {
        try
        {
            if (string.IsNullOrEmpty(assessment.HazardCode))
            {
                _logger.LogWarning("Assessment {AssessmentCode} has no HazardCode", assessment.Code);
                return null;
            }

            _logger.LogInformation("Getting ReportCode via HazardCode {HazardCode} from assessment {AssessmentCode}",
                assessment.HazardCode, assessment.Code);

            var hazardQuery = new GetHazardByCodeQuery(new HazardID(assessment.HazardCode));
            var hazardResult = await _mediator.SendAsync(hazardQuery, CancellationToken.None);

            if (hazardResult.IsSuccess && hazardResult.Value is not null)
            {
                var reportCode = hazardResult.Value.ReportCode;
                _logger.LogInformation("Found ReportCode {ReportCode} for HazardCode {HazardCode}",
                    reportCode, assessment.HazardCode);
                return reportCode;
            }

            _logger.LogWarning("Failed to load Hazard {HazardCode}: {Error}",
                assessment.HazardCode, hazardResult.Error?.Message ?? "Unknown error");
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting ReportCode from assessment {AssessmentCode} via HazardCode {HazardCode}",
                assessment.Code, assessment.HazardCode);
            return null;
        }
    }

    private async Task DeleteAssessment(RiskAssessment assessment)
    {
        if (!await TryAcquireRecordLockAsync(assessment.ReportCode, "DeleteStart").ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var confirmResult = await _dialogService.Confirm(
                message: $"Are you sure you want to delete risk assessment '{assessment.Name}' ({assessment.Code})?\n\nThis action cannot be undone.",
                title: "Confirm Deletion",
                options: new ConfirmOptions
                {
                    OkButtonText = "Yes, Delete",
                    CancelButtonText = "Cancel",
                    Width = "400px"
                });

            if (confirmResult == true)
            {
                _logger.LogInformation("Deleting risk assessment: {Code}", assessment.Code);

                var deleteCommand = new DeleteRiskAssessmentCommand(new RiskAssessmentID(assessment.Id.Value));
                var result = await _mediator.SendAsync(deleteCommand, CancellationToken.None);

                if (result.IsSuccess)
                {
                    await _notificationHelper.ShowSuccessAsync($"Risk assessment '{assessment.Name}' deleted successfully");
                    _logger.LogInformation("Successfully deleted risk assessment: {Code}", assessment.Code);

                    // Refresh the data grid by reloading initial data
                    await LoadInitialData();
                    StateHasChanged();
                }
                else
                {
                    await _notificationHelper.ShowErrorAsync($"Failed to delete risk assessment: {result.Error?.Message}");
                    _logger.LogError("Failed to delete risk assessment {Code}: {Error}", assessment.Code, result.Error?.Message);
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
            _logger.LogError(ex, "Error deleting risk assessment {Code}", assessment.Code);
            await _notificationHelper.ShowErrorAsync("Error deleting risk assessment");
        }
        finally
        {
            await ReleaseActiveRecordLockAsync("DeleteCompleted").ConfigureAwait(false);
        }
    }
    #endregion
}
