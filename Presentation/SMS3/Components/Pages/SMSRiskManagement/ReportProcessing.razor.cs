using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;

using SMS_Application.Interfaces;
using SMS_Application.Commands;
using SMS_Application.Queries;
using SMS_Application.Services;

using SMS_Domain.Entities;
using SMS_Domain.Enums;
using SMS_Domain.Events;
using SMS_Domain.Interfaces;

using SMS_Shared.Configuration;

using SMS3.Components.Shared.UIHelpers;
using SMS3.Components.Shared;
using SMS3.Configuration.Extensions;
using SMS3.Components.Pages.SMSRiskManagement.Models;
using SMS3.Hubs.Contracts;

namespace SMS3.Components.Pages.SMSRiskManagement;

#region Models

public enum ProcessingStatusCategory
{
    Validation,
    RiskAssessment,
    Investigation,
    Mitigation,
    Closed
}

#endregion

/// <summary>
/// Code-behind for ReportProcessing page
/// Manages the comprehensive report processing workflow for all SMS reports
/// </summary>
public partial class ReportProcessing : ComponentBase, IEventReceiver, IDisposable
{
    [Parameter]
    [SupplyParameterFromQuery(Name = "tab")]
    public string? Tab { get; set; }

    [Parameter]
    [SupplyParameterFromQuery(Name = "releaseReportLock")]
    public bool ReleaseReportLock { get; set; }

    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private ILogger<ReportProcessing> _logger { get; set; } = default!;
    [Inject] private IBaseEventBus _eventBus { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;
    [Inject] private ILiveUpdatesPublisher _liveUpdatesPublisher { get; set; } = default!;
    [Inject] private IRecordLockLeaseCoordinator _recordLockLeaseCoordinator { get; set; } = default!;
    [Inject] private NavigationManager _navigation { get; set; } = default!;
    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;

    // Data Properties
    private List<ReportProcessingSummary> _pendingValidation { get; set; } = new();
    private List<ReportProcessingSummary> _pendingRiskAssessment { get; set; } = new();
    private List<ReportProcessingSummary> _pendingInvestigation { get; set; } = new();
    private List<ReportProcessingSummary> _pendingMitigation { get; set; } = new();
    private List<ReportProcessingSummary> _closedReferred { get; set; } = new();
    private readonly Dictionary<string, string> _userIdToFullName = new(StringComparer.OrdinalIgnoreCase);

    private int _selectedTabIndex = 0;
    private bool _isLoading { get; set; } = true;
    private List<SMSOrganizationalUser> _availableApprovers { get; set; } = new();

    private readonly Dictionary<string, int> _userGroupAuthorityByUserCode = new(StringComparer.OrdinalIgnoreCase);
    private string? _selectedApprover { get; set; }

    private bool _showBulkApprovalDialog { get; set; } = false;
    private ReportProcessingSummary? _selectedReportForApproval { get; set; }
    private bool _isProcessingApproval { get; set; } = false;

    // NEW: Description modal dialog properties
    private bool _showDescriptionModal { get; set; } = false;
    private string _selectedDescription { get; set; } = string.Empty;
    private string _selectedReportId { get; set; } = string.Empty;
    private bool _dispatcherRegistered;
    private bool _initialLoadCompleted;
    private readonly HashSet<string> _lockedRecordKeys = new(StringComparer.OrdinalIgnoreCase);
    private string _activeRecordLockKey = string.Empty;
    private string _activeReportCode = string.Empty;
    private bool _holdRecordLockAcrossNavigation = false;

    private string _basicTextStyle = "font-size:smaller;font-weight: 600";

    protected override async Task OnParametersSetAsync()
    {
        _selectedTabIndex = ResolveTabIndex(Tab);

        if (ReleaseReportLock)
        {
            ReleaseReportLock = false;
            await ReleaseActiveRecordLockAsync("ReturnedFromReportValidation");
        }
    }

    protected override async Task OnInitializedAsync()
    {
        if (!_dispatcherRegistered)
        {
            EventBusDispatcher.Register(this, _currentUserService?.UserCode ?? string.Empty, BuildCurrentSessionKey());
            _dispatcherRegistered = true;
        }

        if (_initialLoadCompleted)
        {
            return;
        }

        HydrateLockedRecordKeys();
        await LoadDataAsync();
        _initialLoadCompleted = true;
    }

    private void HydrateLockedRecordKeys()
    {
        _lockedRecordKeys.Clear();
        foreach (var lockKey in RecordLockStateStore.GetLockedKeys())
        {
            _lockedRecordKeys.Add(lockKey);
        }
    }

    private static int ResolveTabIndex(string? tab)
    {
        return tab?.Trim().ToLowerInvariant() switch
        {
            "validation" => 0,
            "riskassessment" => 1,
            "investigation" => 2,
            "mitigation" => 3,
            _ => 0
        };
    }

public void Dispose()
{
    if (_dispatcherRegistered)
    {
        EventBusDispatcher.Unregister(this);
        _dispatcherRegistered = false;
    }

    _recordLockLeaseCoordinator.StopHeartbeat(BuildCurrentSessionKey());
    if (!_holdRecordLockAcrossNavigation)
    {
        _ = InvokeAsync(() => ReleaseActiveRecordLockAsync("NavigationAway"));
    }
}

public async Task HandleEventAsync(NotificationSeverity severity, string title, string message, int duration)
{
    if (title.Contains(LiveUpdateEventNames.RecordEditLocked, StringComparison.OrdinalIgnoreCase)
        || title.Contains(LiveUpdateEventNames.RecordEditReleased, StringComparison.OrdinalIgnoreCase))
    {
        var lockKey = LiveUpdateRecordLockMessage.TryExtractLockKey(message);
        if (LiveUpdateRecordLock.TryGetReportCode(lockKey, out _))
        {
            await InvokeAsync(async () =>
            {
                if (title.Contains(LiveUpdateEventNames.RecordEditLocked, StringComparison.OrdinalIgnoreCase))
                {
                    _lockedRecordKeys.Add(lockKey!);
                }
                else
                {
                    _lockedRecordKeys.Remove(lockKey!);
                    await LoadDataAsync();
                }

                StateHasChanged();
            });
        }

        return;
    }

    if (!title.Contains(LiveUpdateEventNames.RecordCreated, StringComparison.OrdinalIgnoreCase)
        && !title.Contains(LiveUpdateEventNames.ReportReturnedToValidation, StringComparison.OrdinalIgnoreCase)
        && !message.Contains("New API report submitted", StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    await InvokeAsync(async () =>
    {
        await LoadDataAsync();
        await _notificationHelper.ShowInfoAsync(message);
        StateHasChanged();
    });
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
    await _recordLockLeaseCoordinator.OnLockAcquiredAsync(
        BuildCurrentSessionKey(),
        lockKey,
        _currentUserService?.UserCode,
        PublishRecordLockAsync,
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
    await _recordLockLeaseCoordinator.OnLockReleasedAsync(
        BuildCurrentSessionKey(),
        lockKey,
        _currentUserService?.UserCode,
        PublishRecordLockAsync,
        action);
}

private async Task PublishRecordLockAsync(string lockKey, bool isLocked, string action)
{
    await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
    {
        EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
        SourceModule = nameof(ReportProcessing),
        OccurredOn = DateTime.Now,
        ActorUserCode = _currentUserService?.UserCode,
        Message = LiveUpdateRecordLockMessage.Build(lockKey, action, _currentUserService?.UserCode),
        EntityType = nameof(Report),
        EntityCode = lockKey
    });
}

private async Task OnReportActionClicked(string? reportId, string navigationUrl, string action)
{
    if (!await TryAcquireRecordLockAsync(reportId, action))
    {
        return;
    }

    if (string.IsNullOrWhiteSpace(navigationUrl))
    {
        await ReleaseActiveRecordLockAsync($"{action}InvalidNavigation");
        await _notificationHelper.ShowWarningAsync("Unable to navigate because target URL is missing.");
        return;
    }

    _holdRecordLockAcrossNavigation = true;
    _navigation.NavigateToSecure(navigationUrl);
}

private string BuildCurrentSessionKey()
{
    var userCode = _currentUserService?.UserCode ?? "unknown";
    return $"report-processing:{userCode}:{GetHashCode()}";
}

    #region Data Loading
    /// <summary>
    /// ?? Load organizational users who can approve mitigations
    /// </summary>
    private async Task LoadAvailableApprovers(IEnumerable<SMSOrganizationalUser> organizationalUsers)
    {
        try
        {
            _availableApprovers = organizationalUsers
            .Where(u => u.IsActive)
            .ToList();

            await LoadApproverGroupAuthorityAsync(_availableApprovers);

            _logger.LogInformation("Loaded {Count} available approvers", _availableApprovers.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading available approvers");
            _availableApprovers = new List<SMSOrganizationalUser>();
            _userGroupAuthorityByUserCode.Clear();
        }
    }

    private async Task LoadApproverGroupAuthorityAsync(IEnumerable<SMSOrganizationalUser> users)
    {
        _userGroupAuthorityByUserCode.Clear();

        foreach (var user in users)
        {
            if (string.IsNullOrWhiteSpace(user.Code))
            {
                continue;
            }

            var groupsResult = await _mediator.SendAsync(new GetSMSOrganizationalGroupsByUserCodeQuery(user.Code), CancellationToken.None);
            if (groupsResult.IsFailure || groupsResult.Value is null)
            {
                continue;
            }

            var maxGroupAuthority = groupsResult.Value
                .Select(g => ConvertGroupAuthorityToNumericLevel(g.AuthorityLevel))
                .DefaultIfEmpty(0)
                .Max();

            _userGroupAuthorityByUserCode[user.Code] = maxGroupAuthority;
        }
    }

    private static int ConvertGroupAuthorityToNumericLevel(string? authorityLevel)
    {
        if (string.IsNullOrWhiteSpace(authorityLevel))
        {
            return 0;
        }

        return authorityLevel.Trim().ToUpperInvariant() switch
        {
            "EXECUTIVE" => 10,
            "STRATEGIC" => 9,
            "OPERATIONAL" => 8,
            "PROCESS" => 7,
            "SUPPORT" => 6,
            "STANDARD" => 5,
            _ => 0
        };
    }
    private async Task LoadDataAsync()
    {
        try
        {
            _isLoading = true;
            var organizationalUsers = await LoadOrganizationalUsersAsync();
            await LoadUserDisplayMapAsync(organizationalUsers);
            await LoadAvailableApprovers(organizationalUsers);


            // Load core entities using CQRS - ENHANCED to include Investigations and Interviews
            var (reports, hazards, riskAssessments, reportValidations, investigations, interviews) 
                = await LoadCoreEntitiesAsync();

            if (!reports.Any())
            {
                _logger.LogWarning("No reports found - initializing empty lists");
                InitializeEmptyLists();
                return;
            }

            // Create report summaries and categorize - ENHANCED with investigations and interviews
            var reportSummaries = await CreateReportSummariesAsync(reports, hazards, riskAssessments, reportValidations, investigations, interviews);

            CategorizeReports(reportSummaries);
            
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading report processing data");
            InitializeEmptyLists();
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }

    private async Task<List<SMSOrganizationalUser>> LoadOrganizationalUsersAsync()
    {
        var orgUsersResult = await _mediator.SendAsync(new GetAllSMSOrganizationalUsersQuery(), CancellationToken.None);
        return orgUsersResult.IsSuccess && orgUsersResult.Value is not null
            ? orgUsersResult.Value.ToList()
            : new List<SMSOrganizationalUser>();
    }

    private async Task LoadUserDisplayMapAsync(IEnumerable<SMSOrganizationalUser> organizationalUsers)
    {
        _userIdToFullName.Clear();

        var appUsersResult = await _mediator.SendAsync(new GetAllSMSApplicationUsersQuery(), CancellationToken.None);
        if (appUsersResult.IsSuccess && appUsersResult.Value is not null)
        {
            foreach (var user in appUsersResult.Value)
            {
                var fullName = string.Join(" ", new[]
                {
                    user.FirstName?.Value?.Trim() ?? string.Empty,
                    user.LastName?.Value?.Trim() ?? string.Empty
                }.Where(x => !string.IsNullOrWhiteSpace(x)));

                if (string.IsNullOrWhiteSpace(fullName))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(user.Code))
                {
                    _userIdToFullName[user.Code] = fullName;
                }

                var userName = user.UserName?.Value?.Trim();
                if (!string.IsNullOrWhiteSpace(userName))
                {
                    _userIdToFullName[userName] = fullName;
                }
            }
        }

        foreach (var user in organizationalUsers)
        {
            var fullName = string.Join(" ", new[]
            {
                user.FirstName?.Value?.Trim() ?? string.Empty,
                user.LastName?.Value?.Trim() ?? string.Empty
            }.Where(x => !string.IsNullOrWhiteSpace(x)));

            if (string.IsNullOrWhiteSpace(fullName))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(user.Code))
            {
                _userIdToFullName[user.Code] = fullName;
            }

            var userName = user.UserName?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(userName))
            {
                _userIdToFullName[userName] = fullName;
            }
        }
    }

    private string GetUserDisplayName(string? userIdentifier)
    {
        if (string.IsNullOrWhiteSpace(userIdentifier))
        {
            return "Not Assigned";
        }

        return _userIdToFullName.TryGetValue(userIdentifier, out var fullName)
            ? fullName
            : userIdentifier;
    }

    private async Task<(List<Report> reports, List<Hazard> hazards, List<RiskAssessment> riskAssessments, List<SMS_Domain.Entities.ReportValidation> reportValidations, List<Investigation> investigations, List<Interview> interviews)> LoadCoreEntitiesAsync()
    {
        var reports = new List<Report>();
        var hazards = new List<Hazard>();
        var riskAssessments = new List<RiskAssessment>();
        var reportValidations = new List<SMS_Domain.Entities.ReportValidation>();
        var investigations = new List<Investigation>();
        var interviews = new List<Interview>();

        try
        {
            
            // Get all reports
            var reportsQuery = new GetAllReportsQuery();
            var reportsResult = await _mediator.SendAsync(reportsQuery, CancellationToken.None);
            if (reportsResult.IsSuccess)
            {
                reports = reportsResult.Value ?? new List<Report>();
                //_logger.LogWarning("DIAGNOSTIC: Successfully loaded {Count} reports from database", reports.Count);

                // Log details of first few reports for debugging
                //foreach (var report in reports.Take(3))
                //{
                //    _logger.LogWarning("Report: {Code} | Status: {Status} | Stage: {Stage} | SubmittedBy: {SubmittedBy}", 
                //        report.Code, report.Status, report.Stage, report.SubmittedBy);
                //}


            }
            else
            {
                _logger.LogError("DIAGNOSTIC: Failed to retrieve reports: {Error}", reportsResult.Error?.Message);
            }

            
            // Get all hazards
            var hazardsQuery = new GetAllHazardsQuery();
            var hazardsResult = await _mediator.SendAsync(hazardsQuery, CancellationToken.None);
            if (hazardsResult.IsSuccess)
            {
                hazards = hazardsResult.Value ?? new List<Hazard>();
                //_logger.LogWarning("Successfully loaded {Count} hazards from database", hazards.Count);
            }
            else
            {
                _logger.LogError("Failed to retrieve hazards: {Error}", hazardsResult.Error?.Message);
            }

            

            // CRITICAL: Get all report validations to determine which reports have been validated
            var reportValidationsQuery = new GetAllReportValidationsQuery();
            var reportValidationsResult = await _mediator.SendAsync(reportValidationsQuery, CancellationToken.None);
            if (reportValidationsResult.IsSuccess && reportValidationsResult.Value is not null)
            {
                reportValidations = reportValidationsResult.Value.ToList();
                //_logger.LogWarning("Successfully loaded {Count} report validations", reportValidations.Count);

                // Log which reports have been validated for debugging
                //foreach (var validation in reportValidations.Take(3))
                //{
                //    _logger.LogWarning("Validation: Report {ReportCode} | Decision: {Decision} | Type: {Type}",validation.ReportCode, validation.ValidationDecision, validation.ValidationType);
                //}
            }
            else
            {
                _logger.LogWarning("No report validations found or failed to retrieve: {Error}", reportValidationsResult.Error?.Message);
            }

            // Get all risk assessments
            var riskAssessmentsQuery = new GetAllRiskAssessmentsQuery();
            var riskAssessmentsResult = await _mediator.SendAsync(riskAssessmentsQuery, CancellationToken.None);
            if (riskAssessmentsResult.IsSuccess)
            {
                riskAssessments = riskAssessmentsResult.Value ?? new List<RiskAssessment>();
                //_logger.LogInformation("Loaded {Count} risk assessments", riskAssessments.Count);
            }
            else
            {
                _logger.LogError("Failed to retrieve risk assessments: {Error}", riskAssessmentsResult.Error?.Message);
            }

            // NEW: Get all investigations
            var investigationsQuery = new GetAllInvestigationsQuery();
            var investigationsResult = await _mediator.SendAsync(investigationsQuery, CancellationToken.None);
            if (investigationsResult.IsSuccess && investigationsResult.Value is not null)
            {
                investigations = investigationsResult.Value.ToList();
                //_logger.LogInformation("Loaded {Count} investigations", investigations.Count);
            }
            else
            {
                _logger.LogError("Failed to retrieve investigations: {Error}", investigationsResult.Error?.Message);
            }

            // NEW: Get all interviews
            var interviewsQuery = new GetAllInterviewsQuery();
            var interviewsResult = await _mediator.SendAsync(interviewsQuery, CancellationToken.None);
            if (interviewsResult.IsSuccess && interviewsResult.Value is not null)
            {
                interviews = interviewsResult.Value.ToList();
                //_logger.LogInformation("Loaded {Count} interviews", interviews.Count);
            }
            else
            {
                _logger.LogError("Failed to retrieve interviews: {Error}", interviewsResult.Error?.Message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception in LoadCoreEntitiesAsync");
        }

       
        return (reports, hazards, riskAssessments, reportValidations, investigations, interviews);
    }

    #endregion

    #region Report Processing

    
    private async Task<List<ReportProcessingSummary>> CreateReportSummariesAsync(List<Report> reports, List<Hazard> hazards, List<RiskAssessment> riskAssessments, List<SMS_Domain.Entities.ReportValidation> reportValidations, List<Investigation> investigations, List<Interview> interviews)
    {
        var summaries = new List<ReportProcessingSummary>();

        
        foreach (var report in reports)
        {
            try
            {
                if (IsClosedReport(report))
                {
                    _logger.LogInformation("Skipping closed report {ReportCode} from ReportProcessing listing", report.Code);
                    continue;
                }

                // Find ALL hazards for this report
                var reportHazards = hazards.Where(h => h.ReportCode?.Trim() == report.Code?.Trim()).ToList();

                if (!reportHazards.Any())
                {
                    _logger.LogWarning("No hazards found for report {ReportCode}, skipping", report.Code);
                    continue;
                }

                // ? FIXED: Get unique risk assessments for this report (not one per hazard)
                var uniqueRiskAssessments = riskAssessments
                    .Where(ra => reportHazards.Any(h => h.Code?.Trim() == ra.HazardCode?.Trim()))
                    .GroupBy(ra => ra.Code) // Group by assessment code to get unique assessments
                    .Select(g => g.First()) // Take first from each group
                    .ToList();

                // CRITICAL: Find matching report validation (same for all assessments in this report)
                var reportValidation = reportValidations.FirstOrDefault(rv => rv.ReportCode?.Trim() == report.Code?.Trim());

                if (uniqueRiskAssessments.Any())
                {
                    // ? FIXED: Create ONE summary per unique RiskAssessment (not per hazard)
                    foreach (var riskAssessment in uniqueRiskAssessments)
                    {
                        // Find the primary hazard for this assessment
                        var primaryHazard = reportHazards.FirstOrDefault(h => h.Code?.Trim() == riskAssessment.HazardCode?.Trim())
                                           ?? reportHazards.First(); // Fallback to first hazard

                        // Find matching investigation for the primary hazard
                        var investigation = investigations.FirstOrDefault(inv => inv.HazardCode?.Trim() == primaryHazard.Code?.Trim());

                        // Find matching interviews for this investigation
                        var investigationInterviews = investigation is not null ?
                            interviews.Where(iv => iv.InvestigationCode?.Trim() == investigation.Code?.Trim()).ToList() :
                            new List<Interview>();

                        // ? Load mitigations for ALL hazards in this report (since one assessment covers all)
                        var allReportMitigations = new List<MitigationSummary>();
                        var processedMitigationCodes = new HashSet<string>(); // ? Track processed mitigations
                        try
                        {
                            foreach (var hazard in reportHazards)
                            {
                                var mitigationQuery = new GetMitigationsByHazardCodeQuery(hazard.Code);
                                var mitigationResult = await _mediator.SendAsync(mitigationQuery, CancellationToken.None);

                                if (mitigationResult.IsSuccess && mitigationResult.Value?.Any() == true)
                                {
                                    var hazardMitigations = mitigationResult.Value
                                        .Where(m => m.Status == MitigationStatus.PendingApproval && !string.IsNullOrEmpty(m.Code) && !processedMitigationCodes.Contains(m.Code))
                                        .Select(m => new MitigationSummary
                                        {
                                            MitigationCode = m.Code ?? "Unknown",
                                            MitigationName = m.Name ?? "Unnamed Mitigation",
                                            HazardCode = hazard.Code,
                                            HazardDescription = hazard.Description ?? "No description",
                                            HazardRiskLevel = hazard.HazardRiskLevel,
                                            Status = m.Status,
                                            AssignedTo = m.AssignedTo ?? "Not Assigned",
                                            AssignedDepartment = m.AssignedDepartment ?? "Not Assigned",
                                            TargetDate = m.TargetDate,

                                        }).ToList();

                                    // ? Track mitigation codes to prevent duplicates
                                    foreach (var mitigation in hazardMitigations)
                                    {
                                        processedMitigationCodes.Add(mitigation.MitigationCode);
                                    }

                                    allReportMitigations.AddRange(hazardMitigations);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Error loading mitigations for report {ReportCode}", report.Code);
                        }

                        // ? Create ONE summary for this RiskAssessment covering all hazards
                        var summary = new ReportProcessingSummary
                        {
                            ReportId = report.Code ?? "Unknown",
                            ReportDescription = report.Description ?? "No description",
                            ReportStatus = report.Status ?? ReportStatus.Created,
                            ReportStage = report.Stage ?? "NEW",
                            CreatedBy = report.CreatedBy ?? "Unknown",
                            CreatedDate = report.CreatedDate ?? DateTime.Now,

                            // Use PRIMARY hazard info for display
                            HazardId = primaryHazard.Code,
                            HazardTitle = primaryHazard.HazardTitle ?? string.Empty,
                            HazardType = primaryHazard.HazardType ?? "Unknown",
                            HazardCategory = primaryHazard.HazardCategory ?? "Unknown", // NEW: Added for default detection
                            HazardDescription = primaryHazard.Description ?? "No description",
                            HazardInitialAverageScore = primaryHazard.InitialAverageScore,
                            HazardResidualAverageScore = primaryHazard.ResidualAverageScore,
                            Location = primaryHazard.HazardLocation?.Description ?? primaryHazard.LocationArea ?? "Not specified",
                            SubmittedBy = report.SubmittedBy ?? report.CreatedBy ?? report.UpdatedBy ?? "Unknown",
                            //ReportedDate = primaryHazard.SubmittedDate,
                            //IsAnonymous = primaryHazard.IsAnonymous,

                            // Risk Assessment Information
                            RiskAssessmentId = riskAssessment.Code,
                            RiskAssessmentCreatedBy = riskAssessment.CreatedBy,
                            RiskAssessmentCreatedDate = riskAssessment.CreatedDate,
                            RiskAssessmentUpdatedBy = riskAssessment.UpdatedBy,
                            RiskAssessmentUpdatedDate = riskAssessment.UpdatedDate,
                            CurrentAssessmentStep = riskAssessment.CurrentStep,
                            RiskAssessmentStatus = riskAssessment.Status?.ToString() ?? "",
                            AssessmentStage = riskAssessment.Stage ?? "",
                            AssessmentType = riskAssessment.AssessmentType?.Value
                                ?? riskAssessment.AssessmentType?.ToString()
                                ?? "",

                            // Report Validation Information
                            ReportValidationId = reportValidation?.Code,
                            ReportValidatedBy = reportValidation?.ValidatedBy,
                            ValidationType = reportValidation?.ValidationType ?? "",
                            ValidationDecision = reportValidation?.ValidationDecision ?? "",

                            // Investigation Information
                            InvestigationId = investigation?.Code,
                            InvestigationStatus = investigation?.Status?.ToString() ?? "",
                            AssignedInvestigator = investigation?.AssignedInvestigatorId,
                            InvestigationNotes = investigation?.InvestigationNotes,
                            InvestigationStartDate = investigation?.CreatedDate,
                            InterviewCount = investigationInterviews.Count,

                            // ? ALL mitigations from ALL hazards in this report
                            AllMitigations = allReportMitigations,

                            // Status determination
                            StatusCategory = DetermineStatusCategory(report, primaryHazard, riskAssessment, reportValidation, investigation),
                            DaysInStage = CalculateDaysInStage(report, primaryHazard, riskAssessment, reportValidation),
                            AssignedTo = DetermineAssignedTo(report, primaryHazard, riskAssessment, reportValidation, investigation),
                            ValidationUrl = GetValidationUrl(report, primaryHazard, reportValidation)
                        };

                        // NEW: Log when default hazard classification is detected
                        //if (summary.RequiresHazardClassificationUpdate)
                        //{
                        //    _logger.LogWarning("DEFAULT CLASSIFICATION DETECTED - Report {ReportId}, Hazard {HazardId}: Category='{Category}', Type='{Type}'",
                        //        summary.ReportId, summary.HazardId, summary.HazardCategory, summary.HazardType);
                        //}

                        summaries.Add(summary);
                        
                        _logger.LogInformation("Created summary for Report {ReportCode} - RiskAssessment {AssessmentCode} covering {HazardCount} hazards with {MitigationCount} total mitigations",
                            report.Code, riskAssessment.Code, reportHazards.Count, allReportMitigations.Count);
                    }
                }
                else
                {
                    // No risk assessments - create summary with first hazard for other processing categories
                    var primaryHazard = reportHazards.First();
                    var investigation = investigations.FirstOrDefault(inv => inv.HazardCode?.Trim() == primaryHazard.Code?.Trim());
                    var investigationInterviews = investigation is not null ?
                        interviews.Where(iv => iv.InvestigationCode?.Trim() == investigation.Code?.Trim()).ToList() :
                        new List<Interview>();

                    var summary = new ReportProcessingSummary
                    {
                        ReportId = report.Code ?? "Unknown",
                        ReportDescription = report.Description ?? "No description",
                        ReportStatus = report.Status ?? ReportStatus.Created,
                        ReportStage = report.Stage ?? "New",
                        CreatedBy = report.CreatedBy ?? "Unknown",
                        CreatedDate = report.CreatedDate ?? DateTime.Now,

                        HazardId = primaryHazard.Code,
                        HazardTitle = primaryHazard.HazardTitle ?? string.Empty,
                        HazardType = primaryHazard.HazardType ?? "Unknown",
                        HazardCategory = primaryHazard.HazardCategory ?? "Unknown",
                        HazardDescription = primaryHazard.Description ?? "No description",
                        HazardInitialAverageScore = primaryHazard.InitialAverageScore,
                        HazardResidualAverageScore = primaryHazard.ResidualAverageScore,
                        Location = primaryHazard.HazardLocation?.Description ?? primaryHazard.LocationArea ?? "Not specified",
                        SubmittedBy = report.SubmittedBy ?? report.CreatedBy ?? report.UpdatedBy ?? "Unknown",
                        //ReportedDate = primaryHazard.SubmittedDate,
                        //IsAnonymous = primaryHazard.IsAnonymous,

                        // No risk assessment information
                        RiskAssessmentId = null,
                        RiskAssessmentCreatedBy = null,
                        RiskAssessmentCreatedDate = null,
                        RiskAssessmentUpdatedBy = null,
                        RiskAssessmentUpdatedDate = null,
                        CurrentAssessmentStep = 0,
                        RiskAssessmentStatus = "",
                        AssessmentStage = "",
                        AssessmentType = "",

                        // Report Validation Information
                        ReportValidationId = reportValidation?.Code,
                        ReportValidatedBy = reportValidation?.ValidatedBy,
                        ValidationType = reportValidation?.ValidationType ?? "",
                        ValidationDecision = reportValidation?.ValidationDecision ?? "",

                        // Investigation Information
                        InvestigationId = investigation?.Code,
                        InvestigationStatus = investigation?.Status.Value ?? "",
                        AssignedInvestigator = investigation?.AssignedInvestigatorId,
                        InvestigationNotes = investigation?.InvestigationNotes,
                        InvestigationStartDate = investigation?.CreatedDate,
                        InterviewCount = investigationInterviews.Count,

                        // Empty mitigations
                        AllMitigations = new List<MitigationSummary>(),

                        // Status determination
                        StatusCategory = DetermineStatusCategory(report, primaryHazard, null, reportValidation, investigation),
                        DaysInStage = CalculateDaysInStage(report, primaryHazard, null, reportValidation),
                        AssignedTo = DetermineAssignedTo(report, primaryHazard, null, reportValidation, investigation),
                        ValidationUrl = GetValidationUrl(report, primaryHazard, reportValidation)
                    };

                    // NEW: Log when default hazard classification is detected
                    //if (summary.RequiresHazardClassificationUpdate)
                    //{
                    //    _logger.LogWarning("DEFAULT CLASSIFICATION DETECTED - Report {ReportId}, Hazard {HazardId}: Category='{Category}', Type='{Type}'",
                    //        summary.ReportId, summary.HazardId, summary.HazardCategory, summary.HazardType);
                    //}

                    summaries.Add(summary);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating summary for report {ReportCode}", report.Code);
            }
        }

        _logger.LogInformation("Created {SummaryCount} report summaries with {TotalMitigationCount} total mitigations",
            summaries.Count, summaries.Sum(s => s.MitigationCount));
        return summaries;
    }

    private void CategorizeReports(List<ReportProcessingSummary> reports)
    {
        _pendingValidation = reports.Where(r => r.StatusCategory == ProcessingStatusCategory.Validation).ToList();
        _pendingRiskAssessment = reports.Where(r => r.StatusCategory == ProcessingStatusCategory.RiskAssessment).ToList();
        _pendingInvestigation = reports.Where(r => r.StatusCategory == ProcessingStatusCategory.Investigation).ToList();
        _pendingMitigation = reports.Where(r => r.StatusCategory == ProcessingStatusCategory.Mitigation  && r.MitigationCount >0).ToList();

        _closedReferred = reports.Where(r => r.StatusCategory == ProcessingStatusCategory.Closed).ToList();

    }

    #endregion

    #region Helper Methods

    private ProcessingStatusCategory DetermineStatusCategory(Report report, Hazard? hazard, RiskAssessment? riskAssessment, SMS_Domain.Entities.ReportValidation? reportValidation, Investigation? investigation)
    {
        //_logger.LogWarning("CATEGORIZING Report: {ReportCode} | HasValidation: {HasValidation} | ValidationType: {ValidationType} | ValidationDecision: {ValidationDecision} | HasRiskAssessment: {HasRA} | HasInvestigation: {HasInv} | InvStatus: {InvStatus} | InvDecision: {InvDecision}",
         //   report.Code, reportValidation is not null, reportValidation?.ValidationType ?? "NULL", reportValidation?.ValidationDecision ?? "NULL", riskAssessment is not null, investigation is not null, investigation?.Status ?? "NULL", investigation?.DecisionType ?? "NULL");

        // CRITICAL DESIGN CONCEPT: 
        // 1. If Investigation exists and is active -> INVESTIGATION tab (HIGHEST PRIORITY)
        // 2. If no ReportValidation exists -> VALIDATION tab (needs initial validation)
        // 3. If ReportValidation exists but ValidationType is NULL or ValidationDecision is NULL -> VALIDATION tab (reset validation)
        // 4. If ReportValidation exists with decision but no RiskAssessment -> RISK ASSESSMENT tab (validated, needs risk assessment)  
        // 5. If RiskAssessment exists and in progress -> RISK ASSESSMENT tab (assessment in progress)
        // 6. If RiskAssessment complete -> MITIGATION tab

        // HIGHEST PRIORITY: Check for active investigation first - but exclude completed investigations that returned to validation
        if (investigation is not null)
        {
            // FIXED: Use more robust status checking to handle different status formats
            var investigationStatus = InvestigationStatus.FromValue(investigation.Status);

            var isActiveInvestigation = investigationStatus?.IsActiveStatus == true;


            // NEW: Check if investigation completed with ReturnToValidation - SKIP active investigation logic
            if (investigationStatus == InvestigationStatus.InvestigationComplete &&
                string.Equals(investigation.DecisionType, "ReturnToValidation", StringComparison.OrdinalIgnoreCase))
            {
                
                // Continue with validation logic below - do NOT return Investigation
            }
            else if (isActiveInvestigation)
            {
                return ProcessingStatusCategory.Investigation;
            }
            else if (investigationStatus == InvestigationStatus.InvestigationComplete)
            {
                
                // Continue with normal flow below
            }
        }

        // No validation record = needs validation
        if (reportValidation is null)
        {
            //_logger.LogWarning("Report {ReportId} -> VALIDATION (no validation record)", report.Code);
            return ProcessingStatusCategory.Validation;
        }

        // ENHANCED: Check if validation was reset (ValidationType or ValidationDecision is null) - THIS SHOULD CATCH IT!
        if (string.IsNullOrEmpty(reportValidation.ValidationType) || string.IsNullOrEmpty(reportValidation.ValidationDecision))
        {
            //_logger.LogWarning("Report {ReportId} -> VALIDATION (reset validation - ValidationType: {ValidationType}, ValidationDecision: {ValidationDecision}) ? EXPECTED PATH",
            //    report.Code, reportValidation.ValidationType ?? "NULL", reportValidation.ValidationDecision ?? "NULL");
            return ProcessingStatusCategory.Validation;
        }

        // Reports marked as Risk Registry Only remain in Risk Assessment until hazard scoring is complete.
        if (IsRiskRegistryOnlyReport(report))
        {
            var isScored = hazard is not null
                && hazard.InitialAverageScore.HasValue
                && hazard.ResidualAverageScore.HasValue
                && hazard.InitialAverageScore.Value > 0
                && hazard.ResidualAverageScore.Value > 0;

            return isScored
                ? ProcessingStatusCategory.Mitigation
                : ProcessingStatusCategory.RiskAssessment;
        }

        // Has validation with decision but no risk assessment = validated, needs risk assessment
        if (riskAssessment is null)
        {
            //_logger.LogWarning("Report {ReportId} -> RISK ASSESSMENT (validated but no assessment)", report.Code);
            return ProcessingStatusCategory.RiskAssessment;
        }

        // Has risk assessment - determine stage based on progress
        if (riskAssessment.Status == RiskAssessmentStatus.AssignedToAssessor
            || riskAssessment.Status == RiskAssessmentStatus.AssessmentScheduled
            || riskAssessment.Status == RiskAssessmentStatus.AssessmentCreate
            || riskAssessment.Status == RiskAssessmentStatus.AssessmentUnderway)
        {
            // Risk assessment in progress
            var category = riskAssessment.CurrentStep switch
            {
                1 => ProcessingStatusCategory.RiskAssessment, // System Description
                2 => ProcessingStatusCategory.RiskAssessment, // Hazard Identification  
                3 => ProcessingStatusCategory.RiskAssessment, // Risk Analysis
                4 => ProcessingStatusCategory.RiskAssessment, // Risk Assessment
                5 => ProcessingStatusCategory.RiskAssessment, // Still in-progress until assessment status is complete
                _ => ProcessingStatusCategory.RiskAssessment
            };

            //_logger.LogWarning("Report {ReportId} -> {Category} (assessment step {Step})",
            //    report.Code, category, riskAssessment.CurrentStep);
            return category;
        }
        else if (riskAssessment.Status == RiskAssessmentStatus.AssessmentComplete)
        {
            //_logger.LogWarning("Report {ReportId} -> MITIGATION (assessment complete)", report.Code);
            return ProcessingStatusCategory.Mitigation;
        }

        // ? NEW: Check if this report-hazard has mitigations - if so, it should be in Mitigation tab
        // This handles cases where risk assessment might be missing but mitigations exist
        if (hazard is not null)
        {
            //_logger.LogWarning("Report {ReportId} -> Checking if should be MITIGATION (no clear RA status but hazard exists)", report.Code);
            
            // ? ENHANCED: If this is being called from CreateReportSummariesAsync, check mitigation count
            // For now, let's assume any report with an associated hazard that has made it this far
            // should be in mitigation phase unless explicitly in another category
            // This is a temporary fix - you might want to add mitigation count checking here
            return ProcessingStatusCategory.Mitigation;
        }

        // Fallback to hazard/report status for edge cases
        var effectiveStatus = hazard?.Status?.ToString() ?? report.Status ?? "New";

        _logger.LogWarning("Report {ReportId} -> Fallback logic with status: {Status}", report.Code, effectiveStatus);

        return effectiveStatus switch
        {
            "Under Investigation - Information Needed" or "Investigation Required" or "Pending Investigation" or "UNDER_INVESTIGATION" => ProcessingStatusCategory.Investigation,
            "Mitigation Planning" or "In Progress" or "Implementation" or "Tracking" => ProcessingStatusCategory.Mitigation,
            "Closed" or "Referred" or "Completed" or "Closed - Not SMS Risk" or "CLOSED" or "CANCELLED" => ProcessingStatusCategory.Closed,
            _ => ProcessingStatusCategory.RiskAssessment
        };
    }

    private static bool IsRiskRegistryOnlyReport(Report report)
    {
        if (string.IsNullOrWhiteSpace(report.Status))
        {
            return false;
        }

        var normalizedStatus = report.Status.Trim();

        return string.Equals(normalizedStatus, ReportStatus.RiskRegistryOnly, StringComparison.OrdinalIgnoreCase)
               || string.Equals(normalizedStatus, "RISK_REGISTRY_ONLY", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsClosedReport(Report report)
    {
        if (string.IsNullOrWhiteSpace(report.Status))
        {
            return false;
        }

        var normalizedStatus = report.Status.Trim();

        return string.Equals(normalizedStatus, ReportStatus.ReportCloserNonSMSRisk.Value, StringComparison.OrdinalIgnoreCase)
               || string.Equals(normalizedStatus, ReportStatus.ReportCloserHazardEliminated.Value, StringComparison.OrdinalIgnoreCase)
               || string.Equals(normalizedStatus, ReportStatus.MitigationComplete.Value, StringComparison.OrdinalIgnoreCase);
    }

    

    private int CalculateDaysInStage(Report report, Hazard? hazard, RiskAssessment? riskAssessment, SMS_Domain.Entities.ReportValidation? reportValidation)
    {
        // Use the most recent update date to calculate days in current stage
        var referenceDate = riskAssessment?.UpdatedDate ??
                           reportValidation?.UpdatedDate ??
                           hazard?.UpdatedDate ?? hazard?.CreatedDate ??
                           report.UpdatedDate ?? report.CreatedDate ?? DateTime.Now;
        return (DateTime.Now - referenceDate).Days;
    }

    private string? DetermineAssignedTo(Report report, Hazard? hazard, RiskAssessment? riskAssessment, SMS_Domain.Entities.ReportValidation? reportValidation, Investigation? investigation)
    {
        // NEW: Use Investigation assigned investigator if available
        if (investigation is not null && !string.IsNullOrEmpty(investigation.AssignedInvestigatorId))
        {
            return investigation.AssignedInvestigatorId;
        }

        // Use RiskAssessment lead assessor if available
        if (riskAssessment is not null && !string.IsNullOrEmpty(riskAssessment.LeadAssessorId))
        {
            return riskAssessment.LeadAssessorId;
        }

        // Use ReportValidation validator if available
        if (reportValidation is not null && !string.IsNullOrEmpty(reportValidation.ValidatedBy))
        {
            return reportValidation.ValidatedBy;
        }

        // Fallback to category-based assignment
        var category = DetermineStatusCategory(report, hazard, riskAssessment, reportValidation, investigation);
        return category switch
        {
            ProcessingStatusCategory.Validation => "SMS Validation Team",
            ProcessingStatusCategory.RiskAssessment => "Risk Assessment Team",
            ProcessingStatusCategory.Investigation => "Investigative Team",
            ProcessingStatusCategory.Mitigation => "Mitigation Team",
            ProcessingStatusCategory.Closed => "Closed Cases Team",
            _ => "General Review Team"
        };
    }

    private string GetValidationUrl(Report report, Hazard? hazard, SMS_Domain.Entities.ReportValidation? reportValidation)
    {
        // If no validation exists, go to report validation
        if (reportValidation is null)
        {
            return $"/SMSRiskManagement/ReportValidation/{report.Code}";
        }

        // If validation exists but no risk assessment, start risk assessment
        // This would be for the risk assessment tab
        if (!string.IsNullOrEmpty(hazard?.Code))
        {
            return $"/SMSRiskManagement/TechnicalAssessment/{report.Code}/{hazard.Code}/1?returnTo=report-processing";
        }

        // Fallback
        return $"/SMSRiskManagement/ReportValidation/{report.Code}";
    }

    private void InitializeEmptyLists()
    {
        _pendingValidation = new List<ReportProcessingSummary>();
        _pendingRiskAssessment = new List<ReportProcessingSummary>();
        _pendingInvestigation = new List<ReportProcessingSummary>();
        _pendingMitigation = new List<ReportProcessingSummary>();
        _closedReferred = new List<ReportProcessingSummary>();
    }

    #endregion

    #region Tab Rendering

    private RenderFragment RenderValidationTab()
    {
        return builder =>
        {
            if (_isLoading)
            {
                builder.OpenComponent<RadzenProgressBarCircular>(0);
                builder.AddAttribute(1, "ShowValue", false);
                builder.CloseComponent();
                return;
            }

            if (!_pendingValidation.Any())
            {
                RenderEmptyState(builder, "check_circle", "No reports pending validation", "New reports will appear here for SMS risk determination");
                return;
            }

            builder.OpenComponent<RadzenDataGrid<ReportProcessingSummary>>(0);
            builder.AddAttribute(1, "Data", _pendingValidation);
            builder.AddAttribute(2, "AllowSorting", true);
            builder.AddAttribute(3, "AllowPaging", true);
            builder.AddAttribute(4, "PageSize", 10);
            builder.AddAttribute(5, "PagerHorizontalAlign", HorizontalAlign.Left);
            builder.AddAttribute(6, "Columns", (RenderFragment)(columnsBuilder =>
            {
                RenderValidationColumns(columnsBuilder);
            }));
            builder.CloseComponent();
        };
    }

    private RenderFragment RenderRiskAssessmentTab()
    {
        return builder =>
        {
            if (_isLoading)
            {
                builder.OpenComponent<RadzenProgressBarCircular>(0);
                builder.AddAttribute(1, "ShowValue", false);
                builder.CloseComponent();
                return;
            }

            if (!_pendingRiskAssessment.Any())
            {
                RenderEmptyState(builder, "assessment", "No reports pending risk assessment", "Validated reports will appear here for risk assessment");
                return;
            }

            builder.OpenComponent<RadzenDataGrid<ReportProcessingSummary>>(0);
            builder.AddAttribute(1, "Data", _pendingRiskAssessment);
            builder.AddAttribute(2, "AllowSorting", true);
            builder.AddAttribute(3, "AllowPaging", true);
            builder.AddAttribute(4, "PageSize", 10);
            builder.AddAttribute(5, "PagerHorizontalAlign", HorizontalAlign.Left);
            builder.AddAttribute(6, "Columns", (RenderFragment)(columnsBuilder =>
            {
                RenderRiskAssessmentColumns(columnsBuilder);
            }));
            builder.CloseComponent();
        };
    }

    private RenderFragment RenderInvestigationTab()
    {
        return builder =>
        {
            if (_isLoading)
            {
                builder.OpenComponent<RadzenProgressBarCircular>(0);
                builder.AddAttribute(1, "ShowValue", false);
                builder.CloseComponent();
                return;
            }

            if (!_pendingInvestigation.Any())
            {
                RenderEmptyState(builder, "search", "No reports requiring investigation", "Reports needing more information will appear here");
                return;
            }

            builder.OpenComponent<RadzenDataGrid<ReportProcessingSummary>>(0);
            builder.AddAttribute(1, "Data", _pendingInvestigation);
            builder.AddAttribute(2, "AllowSorting", true);
            builder.AddAttribute(3, "AllowPaging", true);
            builder.AddAttribute(4, "PageSize", 10);
            builder.AddAttribute(5, "PagerHorizontalAlign", HorizontalAlign.Left);
            builder.AddAttribute(6, "Columns", (RenderFragment)(columnsBuilder =>
            {
                RenderInvestigationColumns(columnsBuilder);
            }));
            builder.CloseComponent();
        };
    }

    private RenderFragment RenderMitigationTab()
    {
        return builder =>
        {
            if (_isLoading)
            {
                builder.OpenComponent<RadzenProgressBarCircular>(0);
                builder.AddAttribute(1, "ShowValue", false);
                builder.CloseComponent();
                return;
            }

            if (!_pendingMitigation.Any())
            {
                RenderEmptyState(builder, "build", "No reports in mitigation phase", "Approved risk assessments will appear here");
                return;
            }

            // ?? NEW: Render detailed mitigation view instead of simple data grid
            RenderDetailedMitigationView(builder);
        };
    }

    private void RenderDetailedMitigationView(RenderTreeBuilder builder)
    {
        builder.OpenComponent<RadzenStack>(0);
        builder.AddAttribute(1, "Gap", "1.5rem");
        builder.AddAttribute(2, "ChildContent", (RenderFragment)(stackBuilder =>
        {
            foreach (var report in _pendingMitigation)
            {
                // Render each report as a card with its mitigations
                RenderReportMitigationCard(stackBuilder, report);
            }
        }));
        builder.CloseComponent(); // ? FIXED: Close RadzenStack
    }

    private void RenderReportMitigationCard(RenderTreeBuilder builder, ReportProcessingSummary report)
    {
        var isReportLocked = IsRecordLocked(report.ReportId);

        builder.OpenComponent<RadzenCard>(0);
        builder.AddAttribute(1, "Variant", Variant.Outlined);
        builder.AddAttribute(2, "Class", "mb-3");
        builder.AddAttribute(3, "Style", "border-left: 4px solid var(--rz-primary);");
        builder.AddAttribute(4, "ChildContent", (RenderFragment)(cardBuilder =>
        {
            cardBuilder.OpenComponent<RadzenStack>(0);
            cardBuilder.AddAttribute(1, "Gap", "1rem");
            cardBuilder.AddAttribute(2, "ChildContent", (RenderFragment)(stackBuilder =>
            {
                // Header Row with Report/Hazard info and Bulk Approve
                stackBuilder.OpenComponent<RadzenRow>(0);
                stackBuilder.AddAttribute(1, "AlignItems", AlignItems.Center);
                stackBuilder.AddAttribute(2, "JustifyContent", JustifyContent.SpaceBetween);
                stackBuilder.AddAttribute(3, "ChildContent", (RenderFragment)(headerBuilder =>
                {
                    // Left side - Report/Hazard info
                    headerBuilder.OpenComponent<RadzenColumn>(0);
                    headerBuilder.AddAttribute(1, "Size", 12); // Full width hazard summary header
                    headerBuilder.AddAttribute(2, "ChildContent", (RenderFragment)(leftBuilder =>
                    {
                        leftBuilder.OpenComponent<RadzenCard>(0);
                        leftBuilder.AddAttribute(1, "Variant", Variant.Outlined);
                        leftBuilder.AddAttribute(2, "Style", "background: var(--rz-base-50);");
                        leftBuilder.AddAttribute(3, "ChildContent", (RenderFragment)(infoBuilder =>
                        {
                            infoBuilder.OpenComponent<RadzenStack>(0);
                            infoBuilder.AddAttribute(1, "Gap", "0.25rem");
                            infoBuilder.AddAttribute(2, "Style", "padding: 1rem;");
                            infoBuilder.AddAttribute(3, "ChildContent", (RenderFragment)(detailsBuilder =>
                            {
                                detailsBuilder.OpenComponent<RadzenStack>(0);
                                detailsBuilder.AddAttribute(1, "Orientation", Orientation.Horizontal);
                                detailsBuilder.AddAttribute(2, "AlignItems", AlignItems.Center);
                                detailsBuilder.AddAttribute(3, "Gap", "0.5rem");
                                detailsBuilder.AddAttribute(4, "Style", "border-bottom: 1px solid var(--rz-border-color); padding-bottom: 0.25rem; margin-bottom: 0.25rem;");
                                detailsBuilder.AddAttribute(5, "ChildContent", (RenderFragment)(titleBuilder =>
                                {
                                    titleBuilder.OpenComponent<RadzenIcon>(0);
                                    titleBuilder.AddAttribute(1, "Icon", "description");
                                    titleBuilder.AddAttribute(2, "Style", "color: var(--rz-info);");
                                    titleBuilder.CloseComponent();

                                    titleBuilder.OpenComponent<RadzenText>(5);
                                    titleBuilder.AddAttribute(6, "TextStyle", TextStyle.H6);
                                    titleBuilder.AddAttribute(7, "Style", "margin: 0;");
                                    titleBuilder.AddAttribute(8, "Text", $"Report {report.ReportId}");
                                    titleBuilder.CloseComponent();

                                    //titleBuilder.OpenComponent<RadzenBadge>(9);
                                    //titleBuilder.AddAttribute(10, "BadgeStyle", isReportLocked ? BadgeStyle.Warning : BadgeStyle.Success);
                                    //titleBuilder.AddAttribute(11, "Text", isReportLocked ? "Locked" : "Available");
                                    //titleBuilder.CloseComponent();
                                }));
                                detailsBuilder.CloseComponent();

                                detailsBuilder.OpenComponent<RadzenText>(10);
                                detailsBuilder.AddAttribute(11, "TextStyle", TextStyle.Body2);
                                detailsBuilder.AddAttribute(12, "Style", "font-weight: 600; margin: 0;");
                                detailsBuilder.AddAttribute(13, "ChildContent", (RenderFragment)(textBuilder =>
                                {
                                    textBuilder.AddMarkupContent(0, $"<strong>Initial Hazard Code:</strong>{report.HazardId ?? "N/A"}");
                                }));
                                detailsBuilder.CloseComponent();

                                detailsBuilder.OpenComponent<RadzenText>(14);
                                detailsBuilder.AddAttribute(15, "TextStyle", TextStyle.Body2);
                                detailsBuilder.AddAttribute(16, "Style", "font-weight: 600; margin: 0;");
                                detailsBuilder.AddAttribute(17, "ChildContent", (RenderFragment)(textBuilder =>
                                {
                                    textBuilder.AddMarkupContent(0, $"<strong>Category:</strong>{report.HazardCategory ?? "N/A"}");
                                }));
                                detailsBuilder.CloseComponent();

                                detailsBuilder.OpenComponent<RadzenText>(18);
                                detailsBuilder.AddAttribute(19, "TextStyle", TextStyle.Body2);
                                detailsBuilder.AddAttribute(20, "Style", "font-weight: 600; margin: 0;");
                                detailsBuilder.AddAttribute(21, "ChildContent", (RenderFragment)(textBuilder =>
                                {
                                    textBuilder.AddMarkupContent(0, $"<strong>Type:</strong>{report.HazardType ?? "N/A"}");
                                }));
                                detailsBuilder.CloseComponent();

                                detailsBuilder.OpenComponent<RadzenText>(22);
                                detailsBuilder.AddAttribute(23, "TextStyle", TextStyle.Body2);
                                detailsBuilder.AddAttribute(24, "Style", "font-weight: 600; margin: 0;");
                                detailsBuilder.AddAttribute(25, "ChildContent", (RenderFragment)(textBuilder =>
                                {
                                    textBuilder.AddMarkupContent(0, $"<strong>Title:</strong>{report.HazardTitle ?? "N/A"}");
                                }));
                                detailsBuilder.CloseComponent();

                                detailsBuilder.OpenComponent<RadzenText>(26);
                                detailsBuilder.AddAttribute(27, "TextStyle", TextStyle.Body2);
                                detailsBuilder.AddAttribute(28, "Style", "font-weight: 600; margin: 0;");
                                detailsBuilder.AddAttribute(29, "ChildContent", (RenderFragment)(textBuilder =>
                                {
                                    textBuilder.AddMarkupContent(0, "<strong>Description:</strong>");
                                }));
                                detailsBuilder.CloseComponent();

                                detailsBuilder.OpenElement(30, "div");
                                detailsBuilder.AddAttribute(31, "style", "margin: 0; padding: 0.5rem; background: white; border-radius: 4px; border: 1px solid var(--rz-border-color); min-height: 100px; line-height: 1.6;");
                                detailsBuilder.AddContent(32, (MarkupString)(report.HazardDescription ?? "Initial Hazard Description Not Available"));
                                detailsBuilder.CloseElement();
                            }));
                            infoBuilder.CloseComponent();
                        }));
                        leftBuilder.CloseComponent();
                    }));
                    headerBuilder.CloseComponent(); // ? Close RadzenColumn

                    // Right side - Bulk Approve button
                    headerBuilder.OpenComponent<RadzenColumn>(10);
                    headerBuilder.AddAttribute(11, "Size", 12); // ? FIXED: Use int instead of string
                    headerBuilder.AddAttribute(12, "Style", "text-align: right;");
                    headerBuilder.AddAttribute(13, "ChildContent", (RenderFragment)(rightBuilder =>
                    {
                        if (report.HasMitigations)
                        {
                            rightBuilder.OpenElement(0, "div");
                                rightBuilder.AddAttribute(1, "style", "display: flex; justify-content: flex-end; align-items: flex-end; height: 100%; min-height: 100%;");
                                    rightBuilder.OpenComponent<RadzenButton>(0);
                                    rightBuilder.AddAttribute(1, "Text", $"Bulk Approve ({GetApprovableMitigationCount(report)})");
                                    rightBuilder.AddAttribute(2, "Icon", "verified");
                                    rightBuilder.AddAttribute(3, "ButtonStyle", ButtonStyle.Success);
                                    rightBuilder.AddAttribute(4, "Size", ButtonSize.Medium);
                                    rightBuilder.AddAttribute(5, "Click", EventCallback.Factory.Create<MouseEventArgs>(this,
                                        async (args) => await ShowBulkApprovalConfirmation(report)));
                                     rightBuilder.AddAttribute(6, "Disabled", isReportLocked || _isProcessingApproval || GetApprovableMitigationCount(report) == 0);
                                    rightBuilder.CloseComponent(); // ? Close RadzenButton
                            rightBuilder.CloseElement();
                        }
                    }));
                    headerBuilder.CloseComponent(); // ? Close RadzenColumn
                }));
                stackBuilder.CloseComponent(); // ? Close RadzenRow

                // Mitigations List
                if (report.HasMitigations && report.AllMitigations.Any())
                {
                    stackBuilder.OpenComponent<RadzenDataGrid<MitigationSummary>>(20);
                    stackBuilder.AddAttribute(21, "Data", report.AllMitigations);
                    stackBuilder.AddAttribute(22, "AllowSorting", true);
                    stackBuilder.AddAttribute(23, "AllowPaging", false);
                    stackBuilder.AddAttribute(24, "Columns", (RenderFragment)(mitigationColumnsBuilder =>
                    {
                        RenderMitigationDetailColumns(mitigationColumnsBuilder, report);
                    }));
                    stackBuilder.CloseComponent(); // ? Close RadzenDataGrid
                }
                else
                {
                    stackBuilder.OpenComponent<RadzenAlert>(30);
                    stackBuilder.AddAttribute(31, "AlertStyle", AlertStyle.Base);
                    stackBuilder.AddAttribute(32, "Icon", "info");
                    stackBuilder.AddAttribute(33, "ShowIcon", true);
                    stackBuilder.AddAttribute(34, "Text", "No mitigations found for this report-hazard combination.");
                    stackBuilder.CloseComponent(); // ? Close RadzenAlert
                }
            }));
            cardBuilder.CloseComponent(); // ? Close RadzenStack (inner)
        }));
        builder.CloseComponent(); // ? Close RadzenCard
    }

    private void RenderMitigationDetailColumns(RenderTreeBuilder builder, ReportProcessingSummary report)
    {
        // Mitigation Code Column
        builder.OpenComponent<RadzenDataGridColumn<MitigationSummary>>(0);
        builder.AddAttribute(1, "Property", "MitigationCode");
        builder.AddAttribute(2, "Title", "Mitigation ID");
        builder.AddAttribute(3, "Width", "110px");
        builder.AddAttribute(4, "Template", (RenderFragment<MitigationSummary>)(mitigation =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(mitigation.MitigationCode) ? mitigation.MitigationCode : "Not Specified");
                templateBuilder.CloseComponent();
            }
            )));
        builder.CloseComponent();
        
        

        // Mitigation Name Column
        builder.OpenComponent<RadzenDataGridColumn<MitigationSummary>>(10);
        builder.AddAttribute(11, "Property", "MitigationName");
        builder.AddAttribute(12, "Title", "Name");
        builder.AddAttribute(13, "Width", "250px");
        builder.AddAttribute(14, "Template", (RenderFragment<MitigationSummary>)(mitigation =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(mitigation.MitigationName) ? mitigation.MitigationName : "Not Specified");
                templateBuilder.CloseComponent();
            }
            )));
        builder.CloseComponent();

        // Status Column
        builder.OpenComponent<RadzenDataGridColumn<MitigationSummary>>(20);
        builder.AddAttribute(21, "Property", "Status");
        builder.AddAttribute(22, "Title", "Status");
        builder.AddAttribute(23, "Width", "120px");
        builder.AddAttribute(14, "Template", (RenderFragment<MitigationSummary>)(mitigation =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(mitigation.Status) ? mitigation.Status : "Not Specified");
                templateBuilder.CloseComponent();
            }
            )));
        builder.CloseComponent();

        
        // Target Date Column
        builder.OpenComponent<RadzenDataGridColumn<MitigationSummary>>(40);
        builder.AddAttribute(41, "Property", "TargetDate");
        builder.AddAttribute(42, "Title", "Target Date");
        builder.AddAttribute(43, "Width", "120px");
        builder.AddAttribute(44, "FormatString", "{0:MM/dd/yyyy}");
        builder.AddAttribute(45, "Template", (RenderFragment<MitigationSummary>)(mitigation =>
            (templateBuilder =>
            {
                if (mitigation.TargetDate.HasValue)
                {
                    templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                    templateBuilder.AddAttribute(2, "Text", mitigation.TargetDate.Value.ToString("MM/dd/yyyy"));
                    templateBuilder.CloseComponent(); 

        
                }
                else
                {
                    templateBuilder.OpenComponent<RadzenText>(10);
            templateBuilder.AddAttribute(11, "style", _basicTextStyle);
                    templateBuilder.AddAttribute(12, "Text", "Not set");
                    templateBuilder.CloseComponent(); 
                }
            })));
        builder.CloseComponent(); // ? Close RadzenDataGridColumn

        builder.OpenComponent<RadzenDataGridColumn<MitigationSummary>>(50);
        builder.AddAttribute(51, "Property", "AssignedDepartment");
        builder.AddAttribute(52, "Title", "Assigned Organization");
        builder.AddAttribute(53, "Width", "250px");
        builder.AddAttribute(54, "Template", (RenderFragment<MitigationSummary>)(mitigation =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(mitigation.AssignedDepartment) ? mitigation.AssignedDepartment : "Not assigned");
                templateBuilder.CloseComponent(); // ? Close RadzenText
            })));
        builder.CloseComponent(); // ? Close RadzenDataGridColumn

        // Responsible Party Column
        builder.OpenComponent<RadzenDataGridColumn<MitigationSummary>>(60);
        builder.AddAttribute(61, "Property", "AssignedTo");
        builder.AddAttribute(62, "Title", "Assigned To");
        builder.AddAttribute(63, "Width", "150px");
        builder.AddAttribute(64, "Template", (RenderFragment<MitigationSummary>)(mitigation =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(mitigation.AssignedTo) ? mitigation.AssignedTo : "Not assigned");
                templateBuilder.CloseComponent(); // ? Close RadzenText
            })));
        builder.CloseComponent(); // ? Close RadzenDataGridColumn

        // Actions Column - Individual Edit buttons
        builder.OpenComponent<RadzenDataGridColumn<MitigationSummary>>(70);
        builder.AddAttribute(71, "Title", "Actions");
        builder.AddAttribute(72, "Width", "290px");
        builder.AddAttribute(73, "Sortable", false);
        builder.AddAttribute(74, "Template", (RenderFragment<MitigationSummary>)(mitigation =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenStack>(0);
                templateBuilder.AddAttribute(1, "Orientation", Orientation.Horizontal);
                templateBuilder.AddAttribute(2, "Gap", "0.25rem");
                templateBuilder.AddAttribute(3, "ChildContent", (RenderFragment)(actionBuilder =>
                {
                    // Edit Button
                    actionBuilder.OpenComponent<RadzenButton>(0);
                    actionBuilder.AddAttribute(1, "Text", "Edit");
                    actionBuilder.AddAttribute(2, "Icon", "edit");
                    actionBuilder.AddAttribute(3, "ButtonStyle", ButtonStyle.Primary);
                    actionBuilder.AddAttribute(4, "Size", ButtonSize.Small);
                    actionBuilder.AddAttribute(5, "Click", EventCallback.Factory.Create<MouseEventArgs>(this,
                        async (args) => await NavigateToMitigationEdit(mitigation, report.ReportId)));
                    actionBuilder.AddAttribute(6, "Disabled", IsRecordLocked(report.ReportId));
                    actionBuilder.CloseComponent(); // ? Close RadzenButton

                   
                    // View Button
                    actionBuilder.OpenComponent<RadzenButton>(10);
                    actionBuilder.AddAttribute(11, "Text", "View");
                    actionBuilder.AddAttribute(12, "Icon", "visibility");
                    actionBuilder.AddAttribute(13, "ButtonStyle", ButtonStyle.Base);
                    actionBuilder.AddAttribute(14, "Size", ButtonSize.Small);
                    actionBuilder.AddAttribute(15, "Click", EventCallback.Factory.Create<MouseEventArgs>(this,
                        async (args) => await ViewMitigationDetails(mitigation, report.ReportId)));
                    actionBuilder.AddAttribute(16, "Disabled", IsRecordLocked(report.ReportId));
                    actionBuilder.CloseComponent(); // ? Close RadzenButton

                    // Approve Button (individual mitigation)
                    actionBuilder.OpenComponent<RadzenButton>(20);
                    actionBuilder.AddAttribute(21, "Text", "Approve");
                    actionBuilder.AddAttribute(22, "Icon", "verified");
                    actionBuilder.AddAttribute(23, "ButtonStyle", ButtonStyle.Success);
                    actionBuilder.AddAttribute(24, "Size", ButtonSize.Small);
                    actionBuilder.AddAttribute(25, "Click", EventCallback.Factory.Create<MouseEventArgs>(this,
                        async (args) => await QuickApproveMitigation(mitigation, report.ReportId)));
                    actionBuilder.AddAttribute(26, "Disabled", IsRecordLocked(report.ReportId) || _isProcessingApproval || !string.Equals(mitigation.Status, MitigationStatus.PendingApproval.Value, StringComparison.OrdinalIgnoreCase));
                    actionBuilder.CloseComponent(); // ? Close RadzenButton
                }));
                templateBuilder.CloseComponent(); // ? Close RadzenStack
            })));
        builder.CloseComponent(); // ? Close RadzenDataGridColumn
    }

    // Helper methods for mitigation actions
    private async Task NavigateToMitigationEdit(MitigationSummary mitigation, string? reportId)
    {
        try
        {
            if (!await TryAcquireRecordLockAsync(reportId, "MitigationEditStart"))
            {
                return;
            }

            _logger.LogInformation("Navigating to edit mitigation: {Code}", mitigation.MitigationCode);
            _holdRecordLockAcrossNavigation = true;
            _navigation.NavigateToSecure($"/SMSRiskManagement/HazardMitigation/Edit/{mitigation.MitigationCode}");
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("MitigationEditFailed");
            _logger.LogError(ex, "Error navigating to mitigation edit for {Code}", mitigation.MitigationCode);
            await ShowErrorAsyncNotification("Error navigating to mitigation editor");
        }
    }

    private async Task QuickApproveMitigation(MitigationSummary mitigation, string? reportId)
    {
        if (!await TryAcquireRecordLockAsync(reportId, "MitigationApproveStart"))
        {
            return;
        }

        try
        {
            _isProcessingApproval = true;
            StateHasChanged();

            _logger.LogInformation("Quick approving mitigation: {Code}", mitigation.MitigationCode);

            // Load the full mitigation entity
            var mitigationQuery = new GetMitigationByCodeQuery(new MitigationID(mitigation.MitigationCode));
            var mitigationResult = await _mediator.SendAsync(mitigationQuery, CancellationToken.None);

            if (mitigationResult.IsSuccess && mitigationResult.Value is not null)
            {
                var fullMitigation = mitigationResult.Value;
                fullMitigation.Status = MitigationStatus.Approved;
                fullMitigation.ApprovedBy = mitigation.ApprovedBy;
                fullMitigation.UpdatedDate = DateTime.Now;
                fullMitigation.UpdatedBy = _currentUserService.UserCode; // You might want to get the current user

                var updateCommand = new UpdateMitigationCommand(fullMitigation);
                var updateResult = await _mediator.SendAsync(updateCommand, CancellationToken.None);

                if (updateResult.IsSuccess)
                {
                    await ShowSuccessAsyncNotification($"Mitigation {mitigation.MitigationCode} approved successfully");

                    // Update the local summary
                    mitigation.Status = MitigationStatus.Approved;

                    // Reload data to reflect changes
                    await LoadDataAsync();
                }
                else
                {
                    await ShowErrorAsyncNotification($"Failed to approve mitigation: {updateResult.Error?.Message}");
                }
            }
            else
            {
                await ShowErrorAsyncNotification($"Failed to load mitigation details: {mitigationResult.Error?.Message}");
            }
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("MitigationApproveFailed");
            _logger.LogError(ex, "Error quick approving mitigation {Code}", mitigation.MitigationCode);
            await ShowErrorAsyncNotification("Error approving mitigation");
        }
        finally
        {
            await ReleaseActiveRecordLockAsync("MitigationApproveCompleted");
            _isProcessingApproval = false;
            StateHasChanged();
        }
    }

    private async Task ViewMitigationDetails(MitigationSummary mitigation, string? reportId)
    {
        try
        {
            if (!await TryAcquireRecordLockAsync(reportId, "MitigationViewStart"))
            {
                return;
            }

            _logger.LogInformation("Viewing mitigation details: {Code}", mitigation.MitigationCode);
            // You might want to show a details dialog or navigate to a details page
            await ShowInfoAsyncNotification($"Details for mitigation {mitigation.MitigationCode} - Feature to be implemented");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error viewing mitigation details for {Code}", mitigation.MitigationCode);
            await ShowErrorAsyncNotification("Error viewing mitigation details");
        }
        finally
        {
            await ReleaseActiveRecordLockAsync("MitigationViewCompleted");
        }
    }

    private int GetApprovableMitigationCount(ReportProcessingSummary report)
    {
        return report.AllMitigations?.Count(m => m.Status == MitigationStatus.PendingApproval.Value) ?? 0;
    }
    private List<ApproverOption> GetApproversForHighestRiskLevel(ReportProcessingSummary report)
    {
        var highestRiskLevel = GetHighestRiskLevelAcrossAllHazards(report);

        var authorizedApprovers = _availableApprovers
            .Where(user => CanApproveRiskLevel(user, highestRiskLevel))
            .Select(user => ApproverOption.FromUser(user))
            .OrderBy(a => a.DisplayName)
            .ToList();

        _logger.LogInformation("Found {Count} approvers authorized for {RiskLevel} risk level approval",
            authorizedApprovers.Count, highestRiskLevel);

        return authorizedApprovers;
    }
    /// <summary>
    /// ?? Get count of unique hazards in the report
    /// </summary>
    private int GetUniqueHazardCount(ReportProcessingSummary report)
    {
        return report.AllMitigations
            .Select(m => m.HazardCode)
            .Distinct()
            .Count();
    }
    /// <summary>
    /// ?? Get approver details for display with enhanced information
    /// </summary>
    private ApproverOption GetApproverDetails(string approverCode)
    {
        var approver = _availableApprovers.FirstOrDefault(a => a.Code == approverCode);
        if (approver is null)
            return new ApproverOption { Code = approverCode, DisplayName = "Unknown" };

        return new ApproverOption
        {
            Code = approver.Code,
            DisplayName = $"{approver.FirstName?.Value} {approver.LastName?.Value} ({approver.Position})",
            AuthorityLevel = approver.AuthorityLevel?.ToString() ?? "Not specified",
            RiskApprovalAuthority = approver.RiskApprovalAuthority ?? "Not specified",
            Organization = SMSOrganization.FromValue(approver.Organization ?? string.Empty)?.Name
                ?? approver.Organization
                ?? "Not specified",
            Position = approver.Position ?? "Not specified"
        };
    }
    // Notification helper methods (EventBus-driven)
    private async Task ShowSuccessAsyncNotification(string message)
    {
        await _notificationHelper.ShowSuccessAsync(message);
    }

    private async Task ShowErrorAsyncNotification(string message)
    {
        await _notificationHelper.ShowErrorAsync(message);
    }

    private async Task ShowInfoAsyncNotification(string message)
    {
        await _notificationHelper.ShowInfoAsync(message);
    }

    private void RenderEmptyState(RenderTreeBuilder builder, string icon, string title, string description)
    {
        builder.OpenComponent<RadzenStack>(0);
        builder.AddAttribute(1, "Orientation", Orientation.Vertical);
        builder.AddAttribute(2, "AlignItems", AlignItems.Center);
        builder.AddAttribute(3, "Gap", "1rem");
        builder.AddAttribute(4, "Style", "padding: 3rem;");
        builder.AddAttribute(5, "ChildContent", (RenderFragment)(stackBuilder =>
        {
            stackBuilder.OpenComponent<RadzenIcon>(0);
            stackBuilder.AddAttribute(1, "Icon", icon);
            stackBuilder.AddAttribute(2, "Style", "font-size: 4rem; color: var(--rz-text-disabled-color);");
            stackBuilder.CloseComponent();

            stackBuilder.OpenComponent<RadzenText>(3);
            stackBuilder.AddAttribute(4, "TextStyle", TextStyle.H6);
            stackBuilder.AddAttribute(5, "Style", "color: var(--rz-text-disabled-color);");
            stackBuilder.AddAttribute(6, "Text", title);
            stackBuilder.CloseComponent();

            stackBuilder.OpenComponent<RadzenText>(7);
            stackBuilder.AddAttribute(8, "TextStyle", TextStyle.Body1);
            stackBuilder.AddAttribute(9, "Style", "color: var(--rz-text-disabled-color);");
            stackBuilder.AddAttribute(10, "Text", description);
            stackBuilder.CloseComponent();
        }));
        builder.CloseComponent();
    }

    private void RenderValidationColumns(RenderTreeBuilder builder)
    {
        RenderReportIdColumn(builder);
        RenderHazardIdColumn(builder);

        // NEW: Add hazard classification indicator column
        RenderHazardCategoryTypeColumn(builder);

        RenderHazardTitleColumn(builder);

        RenderHazardDescriptionColumn(builder);
        //Status
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(30);
        builder.AddAttribute(31, "Property", "ReportStatus");
        builder.AddAttribute(32, "Title", "Status");
        builder.AddAttribute(33, "Width", "150px");
        builder.AddAttribute(34, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(report.ReportStatus) ? report.ReportStatus : "Not Specified");
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();

        //RenderRecordLockStatusColumn(builder);
        
        // Reported By Column (FIXED: Ensure proper data binding)
        //builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(60);
        //builder.AddAttribute(61, "Property", "SubmittedBy");
        //builder.AddAttribute(62, "Title", "Submitted By");
        //builder.AddAttribute(63, "Width", "120px");
        //builder.AddAttribute(64, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
        //    (templateBuilder =>
        //    {
        //        templateBuilder.OpenComponent<RadzenText>(0);
        //        templateBuilder.AddAttribute(1, "style", _basicTextStyle);
        //        templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(report.SubmittedBy) ? report.SubmittedBy : "Not Specified");
        //        templateBuilder.CloseComponent();
        //    })));
        //builder.CloseComponent();

        // Created Date Column
        //builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(65);
        //builder.AddAttribute(66, "Property", "CreatedDate");
        //builder.AddAttribute(67, "Title", "Report Created");
        //builder.AddAttribute(68, "Width", "120px");
        //builder.AddAttribute(69, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
        //    (templateBuilder =>
        //    {
        //        templateBuilder.OpenComponent<RadzenText>(0);
        //    templateBuilder.AddAttribute(1, "style", _basicTextStyle);
        //        templateBuilder.AddAttribute(2, "Text", report.CreatedDate.ToString("MM/dd/yyyy"));
        //        templateBuilder.CloseComponent();
        //    })));
        //builder.CloseComponent();
        if (_currentUserService.CanUpdate("SMS_Listings_Reports"))
        {
            RenderValidationActionColumn(builder);
        }
    }

    private void RenderHazardCategoryTypeColumn(RenderTreeBuilder builder)
    {
        // NEW: Hazard Classification Status Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(7);
        builder.AddAttribute(8, "Title", "Category / Type");
        builder.AddAttribute(9, "Width", "200px");
        builder.AddAttribute(10, "Sortable", false);
        builder.AddAttribute(11, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                if (report.RequiresHazardClassificationUpdate)
                {
                    // Show orange warning badge for default values
                    templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                    templateBuilder.AddAttribute(2, "Text", $"{report.HazardCategory} / {report.HazardType}");
                    templateBuilder.AddAttribute(3, "Title", $"{report.HazardCategory} / {report.HazardType}");
                    templateBuilder.CloseComponent();
                }
                else
                {
                    // Show green success badge for properly classified
                    templateBuilder.OpenComponent<RadzenBadge>(0);
                    templateBuilder.AddAttribute(1, "BadgeStyle", BadgeStyle.Success);
                    templateBuilder.AddAttribute(2, "Shade", Shade.Default);
            //templateBuilder.AddAttribute(3, "style", _basicTextStyle);
                    templateBuilder.AddAttribute(4, "Text", $"{report.HazardCategory}/ {report.HazardType}");
                    templateBuilder.AddAttribute(5, "Title", $"{report.HazardCategory} / {report.HazardType}");
                    templateBuilder.CloseComponent();
                }
            })));
        builder.CloseComponent();
    }

    private void RenderValidationActionColumn(RenderTreeBuilder builder)
    {
        // Actions Column 
        
            builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(80);
            builder.AddAttribute(81, "Title", "Actions");
            builder.AddAttribute(82, "Width", "170px"); // Slightly wider for "Validate Report" text
            builder.AddAttribute(83, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
                (templateBuilder =>
                {
                    // NEW: Determine button properties based on default hazard classification
                    var buttonText = report.ActionButtonText;
                    var buttonStyle = report.RequiresHazardClassificationUpdate ? ButtonStyle.Warning : ButtonStyle.Success;
                    var buttonIcon = report.RequiresHazardClassificationUpdate ? "warning" : "check_circle";
                    var navigationUrl = report.SmartUrl;

                    templateBuilder.OpenComponent<RadzenButton>(0);
                    templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                    templateBuilder.AddAttribute(2, "Text", buttonText);
                    templateBuilder.AddAttribute(3, "Icon", buttonIcon);
                    templateBuilder.AddAttribute(4, "ButtonStyle", buttonStyle);
                    templateBuilder.AddAttribute(5, "Size", ButtonSize.Small);
                    templateBuilder.AddAttribute(6, "Click", EventCallback.Factory.Create<MouseEventArgs>(this,
                        async (args) => await OnReportActionClicked(report.ReportId, navigationUrl, "ValidationStart")));
                    templateBuilder.AddAttribute(7, "Disabled", IsRecordLocked(report.ReportId));
                    templateBuilder.CloseComponent();
                })));
            builder.CloseComponent();
        
    }

    private void RenderHazardTitleColumn(RenderTreeBuilder builder)
    {
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(12);
        builder.AddAttribute(13, "Property", "HazardTitle");
        builder.AddAttribute(14, "Title", "Hazard Title");
        builder.AddAttribute(15, "Width", "220px");
        builder.AddAttribute(16, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", string.IsNullOrWhiteSpace(report.HazardTitle) ? "Not Specified" : report.HazardTitle);
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();
    }

    private void RenderReportIdColumn(RenderTreeBuilder builder)
    {
        // Report ID Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(0);
        builder.AddAttribute(1, "Property", "ReportId");
        builder.AddAttribute(2, "Title", "Report ID");
        builder.AddAttribute(3, "Width", "100px");
        builder.AddAttribute(4, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
                {
                    templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                    templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(report.ReportId) ? report.ReportId : "Not Specified");
                    templateBuilder.CloseComponent();
                }
            )));
        builder.CloseComponent();
    }
    private void RenderInvestigationIdColumn(RenderTreeBuilder builder)
    {
        // Report ID Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(0);
        builder.AddAttribute(1, "Property", "InvestigationId");
        builder.AddAttribute(2, "Title", "Investigation ID");
        builder.AddAttribute(3, "Width", "150px");
        builder.AddAttribute(4, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(report.InvestigationId) ? report.InvestigationId : "Not Specified");
                templateBuilder.CloseComponent();
            }
            )));
        builder.CloseComponent();
    }
    private void RenderHazardIdColumn(RenderTreeBuilder builder)
    {
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(5);
        builder.AddAttribute(6, "Property", "HazardId");
        builder.AddAttribute(7, "Title", "Hazard ID");
        builder.AddAttribute(8, "Width", "100px");
        builder.AddAttribute(9, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(report.HazardId) ? report.HazardId : "Not Specified");
                templateBuilder.CloseComponent();
            }
            )));
        builder.CloseComponent();
    }

    private void RenderRiskAssessmentIdColumn(RenderTreeBuilder builder)
    {
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(10);
        builder.AddAttribute(11, "Property", "RiskAssessmentId");
        builder.AddAttribute(12, "Title", "Risk Assessment ID");
        builder.AddAttribute(13, "Width", "100px");
        builder.AddAttribute(14, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(report.RiskAssessmentId) ? report.RiskAssessmentId : "Not Specified");
                templateBuilder.CloseComponent();
            }
            )));
        builder.CloseComponent();
    }

    private void RenderHazardDescriptionColumn(RenderTreeBuilder builder, bool includeActions = true)
    {
        // Description Column - NEW: Changed to button for modal dialog
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(10);
        builder.AddAttribute(11, "Title", "Description");
        builder.AddAttribute(12, "Width", "100px");
        builder.AddAttribute(13, "Sortable", false);
        builder.AddAttribute(14, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenButton>(0);
                templateBuilder.AddAttribute(1, "Text", "Description");
                templateBuilder.AddAttribute(2, "Icon", "description");
                templateBuilder.AddAttribute(3, "ButtonStyle", ButtonStyle.Base);
                templateBuilder.AddAttribute(4, "Variant", Variant.Text);
                templateBuilder.AddAttribute(5, "Size", ButtonSize.ExtraSmall);
                templateBuilder.AddAttribute(6, "Title", "Click to view full description");
                templateBuilder.AddAttribute(7, "Class", "description-button");
                templateBuilder.AddAttribute(8, "Click", EventCallback.Factory.Create<MouseEventArgs>(this,
                    (args) => ShowDescriptionDialog(report)));
                templateBuilder.AddAttribute(9, "Disabled", IsRecordLocked(report.ReportId));
                templateBuilder.CloseComponent();
            }
             )));
        builder.CloseComponent();
    }

    private void RenderRecordLockStatusColumn(RenderTreeBuilder builder)
    {
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(490);
        builder.AddAttribute(491, "Title", "Lock");
        builder.AddAttribute(492, "Width", "95px");
        builder.AddAttribute(493, "Sortable", false);
        builder.AddAttribute(494, "Filterable", false);
        builder.AddAttribute(495, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                var isLocked = IsRecordLocked(report.ReportId);
                templateBuilder.OpenComponent<RadzenBadge>(0);
                templateBuilder.AddAttribute(1, "BadgeStyle", isLocked ? BadgeStyle.Warning : BadgeStyle.Success);
                templateBuilder.AddAttribute(2, "Text", isLocked ? "Locked" : "Available");
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();
    }

    private void RenderRiskAssessmentColumns(RenderTreeBuilder builder)
    {
        RenderReportIdColumn(builder);
        RenderHazardIdColumn(builder);
        RenderRiskAssessmentIdColumn(builder);
        RenderHazardTitleColumn(builder);
        RenderHazardDescriptionColumn(builder, false);
        //RenderRecordLockStatusColumn(builder);

        // Validated By Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(24);
        builder.AddAttribute(25, "Property", "ReportValidatedBy");
        builder.AddAttribute(26, "Title", "Validated By");
        builder.AddAttribute(27, "Width", "160px");
        builder.AddAttribute(28, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", GetUserDisplayName(report.ReportValidatedBy));
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();

        // Created Date Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(25);
        builder.AddAttribute(26, "Property", "RiskAssessmentCreatedDate");
        builder.AddAttribute(27, "Title", "Created Date");
        builder.AddAttribute(28, "Width", "150px");
        builder.AddAttribute(29, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", report.RiskAssessmentCreatedDate?.ToString("MM/dd/yyyy hh:mm tt") ?? "Not Specified");
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();

        // Assigned To Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(20);
        builder.AddAttribute(21, "Property", "AssignedTo");
        builder.AddAttribute(22, "Title", "Assigned To");
        builder.AddAttribute(23, "Width", "125px");
        builder.AddAttribute(24, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", GetUserDisplayName(report.AssignedTo));
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();

        // Updated Date Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(26);
        builder.AddAttribute(27, "Property", "RiskAssessmentUpdatedDate");
        builder.AddAttribute(28, "Title", "Updated Date");
        builder.AddAttribute(29, "Width", "150px");
        builder.AddAttribute(30, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", report.RiskAssessmentUpdatedDate?.ToString("MM/dd/yyyy hh:mm tt") ?? "Not Specified");
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();

        // Processing Time Column
        //builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(27);
        //builder.AddAttribute(28, "Property", "RiskAssessmentProcessingTime");
        //builder.AddAttribute(29, "Title", "Processing Time");
        //builder.AddAttribute(30, "Width", "140px");
        //builder.AddAttribute(31, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
        //    (templateBuilder =>
        //    {
        //        templateBuilder.OpenComponent<RadzenText>(0);
        //        templateBuilder.AddAttribute(1, "style", _basicTextStyle);
        //        templateBuilder.AddAttribute(2, "Text", report.RiskAssessmentProcessingTime);
        //        templateBuilder.CloseComponent();
        //    })));
        //builder.CloseComponent();

        if (_currentUserService.CanUpdate("SMS_Listings_RiskAssessments"))
            {
                RenderRiskAssessmentActionColumn(builder);
            }


       
    }

    private void RenderRiskAssessmentActionColumn(RenderTreeBuilder builder)
    {
        // Actions Column 

        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(100);
        builder.AddAttribute(101, "Title", "Actions");
        builder.AddAttribute(102, "Width", "200px");
        builder.AddAttribute(103, "Sortable", false);
        builder.AddAttribute(104, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenButton>(0);
            templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", report.ActionButtonText);
                templateBuilder.AddAttribute(3, "Icon", GetAssessmentIcon(report));
                templateBuilder.AddAttribute(4, "ButtonStyle", GetAssessmentButtonStyle(report));
                templateBuilder.AddAttribute(5, "Size", ButtonSize.Small);
                templateBuilder.AddAttribute(6, "Click", EventCallback.Factory.Create<MouseEventArgs>(this,
                    async (args) => await OnReportActionClicked(report.ReportId, report.SmartUrl, "RiskAssessmentStart")));
                templateBuilder.AddAttribute(7, "Disabled", IsRecordLocked(report.ReportId));
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();
    }

    private void RenderInvestigationColumns(RenderTreeBuilder builder)
    {
        RenderReportIdColumn(builder);
        RenderHazardIdColumn(builder);
        RenderInvestigationIdColumn(builder);
        RenderHazardTitleColumn(builder);
        RenderHazardDescriptionColumn(builder);
        //RenderRecordLockStatusColumn(builder);

        // Investigation Status Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(15);
        builder.AddAttribute(16, "Property", "InvestigationStatus");
        builder.AddAttribute(17, "Title", "Status");
        builder.AddAttribute(18, "Width", "150px");
        builder.AddAttribute(19, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                var statusText = report.HasInvestigation ? report.InvestigationStatus : "Not Started";

                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", !string.IsNullOrEmpty(report.InvestigationStatus) ? report.InvestigationStatus : "Not Specified");
                templateBuilder.CloseComponent();
            }
            )));
        builder.CloseComponent();

        // Assigned Investigator Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(20);
        builder.AddAttribute(21, "Property", "AssignedInvestigator");
        builder.AddAttribute(22, "Title", "Assigned To");
        builder.AddAttribute(23, "Width", "125px");
        builder.AddAttribute(24, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", GetUserDisplayName(report.AssignedInvestigator));
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();

        // Interview Count Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(25);
        builder.AddAttribute(26, "Property", "InterviewCount");
        builder.AddAttribute(27, "Title", "Interviews");
        builder.AddAttribute(28, "Width", "80px");
        builder.AddAttribute(29, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", report.InterviewCount.ToString() ?? "Not Assigned");
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();

        // Days in Investigation Column
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(30);
        builder.AddAttribute(31, "Property", "DaysInInvestigation");
        builder.AddAttribute(32, "Title", "Days in Investigation");
        builder.AddAttribute(33, "Width", "140px");
        builder.AddAttribute(34, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                templateBuilder.OpenComponent<RadzenText>(0);
                templateBuilder.AddAttribute(1, "style", _basicTextStyle);
                templateBuilder.AddAttribute(2, "Text", report.HasInvestigation ? report.DaysInInvestigation.ToString() : "N/A");
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();

        // Actions Column
        if (_currentUserService.CanUpdate("SMS_Listings_Investigations"))
        {
            RenderInvestigationActionColumn(builder);
        }
    }

    private void RenderInvestigationActionColumn(RenderTreeBuilder builder)
    {
        builder.OpenComponent<RadzenDataGridColumn<ReportProcessingSummary>>(50);
        builder.AddAttribute(51, "Title", "Actions");
        builder.AddAttribute(52, "Width", "175px");
        builder.AddAttribute(53, "Sortable", false);
        builder.AddAttribute(54, "Template", (RenderFragment<ReportProcessingSummary>)(report =>
            (templateBuilder =>
            {
                var buttonText = report.HasInvestigation ? "Continue Investigation" : "Start Investigation";
                var buttonIcon = report.HasInvestigation ? "edit" : "search";
                var buttonStyle = report.HasInvestigation ? ButtonStyle.Primary : ButtonStyle.Warning;

                templateBuilder.OpenComponent<RadzenButton>(0);
                templateBuilder.AddAttribute(1, "Text", buttonText);
                templateBuilder.AddAttribute(2, "Icon", buttonIcon);
                templateBuilder.AddAttribute(3, "ButtonStyle", buttonStyle);
                templateBuilder.AddAttribute(4, "Size", ButtonSize.Small);
                templateBuilder.AddAttribute(5, "Click", EventCallback.Factory.Create<MouseEventArgs>(this,
                    async (args) => await OnReportActionClicked(report.ReportId, report.SmartUrl, "InvestigationStart")));
                templateBuilder.AddAttribute(6, "Disabled", IsRecordLocked(report.ReportId));
                templateBuilder.CloseComponent();
            })));
        builder.CloseComponent();
    }


    #endregion

    #region Helper Methods for Rendering


    private async Task ShowBulkApprovalConfirmation(ReportProcessingSummary report)
    {
        try
        {
            if (!await TryAcquireRecordLockAsync(report?.ReportId, "BulkApprovalDialogOpen"))
            {
                return;
            }

            _selectedReportForApproval = report;
            _showBulkApprovalDialog = true;
            StateHasChanged();

            _logger.LogInformation("Showing bulk approval confirmation for report {ReportId} - hazard {HazardId}",
                report.ReportId, report.HazardId);
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("BulkApprovalDialogOpenFailed");
            _logger.LogError(ex, "Error showing bulk approval confirmation for report {ReportId}", report.ReportId);
            await ShowErrorAsyncNotification("Error showing approval confirmation dialog");
        }
    }

    private string GetAssessmentIcon(ReportProcessingSummary report)
    {
        if (report.StatusCategory == ProcessingStatusCategory.Validation)
        {
            return "check";
        }
        else if (report.StatusCategory == ProcessingStatusCategory.RiskAssessment)
        {
            return "assessment";
        }
        else if (report.StatusCategory == ProcessingStatusCategory.Investigation)
        {
            return "search";
        }
        else if (report.StatusCategory == ProcessingStatusCategory.Mitigation)
        {
            return "build";
        }
        else if (report.StatusCategory == ProcessingStatusCategory.Closed)
        {
            return "archive";
        }

        // Default icon
        return "description";
    }

    private ButtonStyle GetAssessmentButtonStyle(ReportProcessingSummary report)
    {
        // NEW: Handle default hazard classification first
        if (report.RequiresHazardClassificationUpdate)
        {
            return ButtonStyle.Warning; // Orange for defaults requiring attention
        }

        if (report.StatusCategory == ProcessingStatusCategory.Validation)
        {
            return ButtonStyle.Success;
        }
        else if (report.StatusCategory == ProcessingStatusCategory.RiskAssessment)
        {
            return ButtonStyle.Primary;
        }
        else if (report.StatusCategory == ProcessingStatusCategory.Investigation)
        {
            return ButtonStyle.Warning;
        }
        else if (report.StatusCategory == ProcessingStatusCategory.Mitigation)
        {
            return ButtonStyle.Secondary;
        }
        else if (report.StatusCategory == ProcessingStatusCategory.Closed)
        {
            return ButtonStyle.Base;
        }

        // Default style
        return ButtonStyle.Secondary;
    }

    #endregion

    #region Bulk Approval Methods

    private async Task BulkApproveAllMitigationsForReport(string reportId, string approverCode)
    {
        try
        {
            _isProcessingApproval = true;
            StateHasChanged();

            _logger.LogInformation("Starting bulk approval for ALL mitigations in report: {ReportId}", reportId);

            var hazardsQuery = new GetAllHazardsQuery();
            var hazardsResult = await _mediator.SendAsync(hazardsQuery, CancellationToken.None);

            if (!hazardsResult.IsSuccess || hazardsResult.Value is null)
            {
                await ShowErrorAsyncNotification("Failed to load hazard data");
                return;
            }

            var reportHazards = hazardsResult.Value.Where(h => h.ReportCode?.Trim() == reportId?.Trim()).ToList();

            if (!reportHazards.Any())
            {
                await ShowErrorAsyncNotification($"No hazards found for report {reportId}");
                return;
            }

            var successCount = 0;
            var errorCount = 0;
            var processedMitigationCodes = new HashSet<string>();

            foreach (var hazard in reportHazards)
            {
                try
                {
                    _logger.LogInformation("Processing mitigations for hazard: {HazardCode}", hazard.Code);

                    var mitigationQuery = new GetMitigationsByHazardCodeQuery(hazard.Code);
                    var mitigationResult = await _mediator.SendAsync(mitigationQuery, CancellationToken.None);

                    if (mitigationResult.IsSuccess && mitigationResult.Value?.Any() == true)
                    {
                        // ? FIXED: Filter for PENDING_APPROVAL using enum value
                        var pendingMitigations = mitigationResult.Value
                            .Where(m => !string.IsNullOrEmpty(m.Code) &&
                                       !processedMitigationCodes.Contains(m.Code) &&
                                       m.Status == MitigationStatus.PendingApproval) 
                            .ToList();

                        _logger.LogInformation("Found {Count} pending mitigations for hazard {HazardCode}: {MitigationCodes}",
                            pendingMitigations.Count, hazard.Code,
                            string.Join(", ", pendingMitigations.Select(m => $"{m.Code}({m.Status})")));

                        // Approve each pending mitigation
                        foreach (var mitigation in pendingMitigations)
                        {
                            try
                            {
                                processedMitigationCodes.Add(mitigation.Code);
                                
                                // ? Update mitigation status using enum value
                                mitigation.Status = MitigationStatus.Approved; 
                                mitigation.UpdatedDate = DateTime.Now;
                                mitigation.UpdatedBy = _currentUserService?.UserCode;
                                mitigation.ApprovedBy = approverCode;
                                var updateCommand = new UpdateMitigationCommand(mitigation);
                                var updateResult = await _mediator.SendAsync(updateCommand, CancellationToken.None);

                                if (updateResult.IsSuccess)
                                {
                                    successCount++;
                                    _logger.LogInformation("Approved mitigation: {Code} for hazard {HazardCode}", mitigation.Code, hazard.Code);
                                }
                                else
                                {
                                    errorCount++;
                                    _logger.LogError("Failed to approve mitigation {Code}: {Error}", mitigation.Code, updateResult.Error?.Message);
                                }
                            }
                            catch (Exception ex)
                            {
                                errorCount++;
                                _logger.LogError(ex, "Error approving mitigation {Code} for hazard {HazardCode}", mitigation.Code, hazard.Code);
                            }
                        }
                    }
                    else
                    {
                        _logger.LogWarning("No mitigations found for hazard {HazardCode}", hazard.Code);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing mitigations for hazard {HazardCode}", hazard.Code);
                }
            }

            bool flowControl = await UpdateReportStatus(reportId, ReportStatus.InMitigation);
            if (!flowControl)
            {
                return;
            }

            if (successCount > 0)
            {
                await ShowSuccessAsyncNotification($"Successfully approved {successCount} mitigation(s) across {reportHazards.Count} hazard(s) for report {reportId}");
                await LoadDataAsync();
            }
            else if (errorCount == 0)
            {
                await ShowInfoAsyncNotification($"No pending mitigations found for report {reportId}");
            }

            if (errorCount > 0)
            {
                await ShowErrorAsyncNotification($"Failed to approve {errorCount} mitigation(s). Please check logs for details.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during bulk approval for report {ReportId}", reportId);
            await ShowErrorAsyncNotification($"Error during bulk approval for report {reportId}: {ex.Message}");
        }
        finally
        {
            _isProcessingApproval = false;
            StateHasChanged();
        }
    }

    private async Task<bool> UpdateReportStatus(string reportId, ReportStatus status)
    {
        
            var cmd = new UpdateReportStatusCommand(reportId, status, _currentUserService.UserCode);
            var cmdResult = await _mediator.SendAsync(cmd, CancellationToken.None);
            if (!cmdResult.IsSuccess)
            {
                await ShowErrorAsyncNotification($"Report{reportId} Status Was not Updated");
                return false;
            }
            else
            {
                await ShowSuccessAsyncNotification($"Report{reportId} Status Was Updated");
                return true;
            }


            
    }

    /// <summary>
    /// ?? KEY METHOD: Get the highest risk level across ALL hazards in the report
    /// This considers Critical > High > Medium > Low priority
    /// </summary>
    private string GetHighestRiskLevelAcrossAllHazards(ReportProcessingSummary report)
    {
        if (!report.HasMitigations || !report.AllMitigations.Any())
            return RiskLevel.Low.Name; // ? Use enum instead of "Low"

        var riskLevels = report.AllMitigations
            .Select(m => m.HazardRiskLevel?.Name ?? RiskLevel.Low.Name) // ? Use enum instead of "Low"
            .Distinct()
            .ToList();

        // ?? CRITICAL BUSINESS LOGIC: Prioritize risk levels using enum values
        if (riskLevels.Any(r => r.Equals(RiskLevel.Critical.Name, StringComparison.OrdinalIgnoreCase))) return RiskLevel.Critical.Name;
        if (riskLevels.Any(r => r.Equals(RiskLevel.High.Name, StringComparison.OrdinalIgnoreCase))) return RiskLevel.High.Name;
        if (riskLevels.Any(r => r.Equals(RiskLevel.Medium.Name, StringComparison.OrdinalIgnoreCase))) return RiskLevel.Medium.Name;
        //if (riskLevels.Any(r => r.Equals(RiskLevel.Low.Name, StringComparison.OrdinalIgnoreCase))) return RiskLevel.Low.Name;

        return RiskLevel.Low.Name; // ? Use enum instead of "Low"
    }

    /// <summary>
    /// ?? BUSINESS RULES: Determine if a user can approve mitigations for a given risk level
    /// Uses SMSOrganizationalLevel enum and integer AuthorityLevel with proper enum lookups
    /// </summary>
    private bool CanApproveRiskLevel(SMSOrganizationalUser user, string riskLevel)
    {
        // Get the risk level enum to check required authority level
        var riskLevelEnum = RiskLevel.GetAllValues()
            .FirstOrDefault(rl => rl.Name.Equals(riskLevel, StringComparison.OrdinalIgnoreCase));

        if (riskLevelEnum is null)
            return false;

        // Primary check: User's integer AuthorityLevel
        if (user.AuthorityLevel.HasValue && user.AuthorityLevel.Value >= riskLevelEnum.RequiredAuthorityLevel)
        {
            return true;
        }

        // Secondary check: User's OrganizationLevel enum authority
        if (user.OrganizationLevel?.AuthorityLevel >= riskLevelEnum.RequiredAuthorityLevel)
        {
            return true;
        }

        // Group authority check: user can approve if any assigned organizational group authority meets the threshold.
        if (!string.IsNullOrWhiteSpace(user.Code)
            && _userGroupAuthorityByUserCode.TryGetValue(user.Code, out var maxGroupAuthority)
            && maxGroupAuthority >= riskLevelEnum.RequiredAuthorityLevel)
        {
            return true;
        }

        // Tertiary check: Specific role-based approval using RiskLevel's ApproverRoles
        if (user.OrganizationLevel is not null && riskLevelEnum.ApproverRoles.Contains(user.OrganizationLevel.Value))
        {
            return true;
        }

        // Fallback check: String-based RiskApprovalAuthority (for legacy compatibility)
        var userRiskAuthority = user.RiskApprovalAuthority?.ToUpper();
        if (!string.IsNullOrEmpty(userRiskAuthority))
        {
            // Check if user's risk approval authority includes this risk level
            return userRiskAuthority.Contains(riskLevelEnum.Value.ToUpper());
        }

        return false;
    }
    /// <summary>
    /// Get Radzen BadgeStyle for risk level (presentation layer extension)
    /// </summary>
    private BadgeStyle GetRiskLevelBadgeStyle(RiskLevel? riskLevel)
    {
        if (riskLevel is null)
            return BadgeStyle.Secondary;

        return riskLevel.BootstrapClass switch
        {
            "danger" => BadgeStyle.Danger,
            "warning" => BadgeStyle.Warning,
            "success" => BadgeStyle.Success,
            "secondary" => BadgeStyle.Secondary,
            _ => BadgeStyle.Secondary
        };
    }
    

    /// <summary>
    /// Get Radzen BadgeStyle for risk level by name (presentation layer logic)
    /// </summary>
    private BadgeStyle GetRiskLevelBadgeStyle(string? riskLevelName)
    {
        if (string.IsNullOrEmpty(riskLevelName))
            return BadgeStyle.Secondary;

        var riskLevel = RiskLevel.GetAllValues()
            .FirstOrDefault(rl => rl.Name.Equals(riskLevelName, StringComparison.OrdinalIgnoreCase));

        return GetRiskLevelBadgeStyle(riskLevel);
    }

    /// <summary>
    /// Helper method for risk level priority ordering using enum values
    /// </summary>
    private int GetRiskPriority(string riskLevel)
    {
        if (string.IsNullOrWhiteSpace(riskLevel))
            return 0;

        return riskLevel.ToUpperInvariant() switch
        {
            _ when riskLevel.Equals(RiskLevel.Critical.Name, StringComparison.OrdinalIgnoreCase) => 4,
            _ when riskLevel.Equals(RiskLevel.High.Name, StringComparison.OrdinalIgnoreCase) => 3,
            _ when riskLevel.Equals(RiskLevel.Medium.Name, StringComparison.OrdinalIgnoreCase) => 2,
            _ when riskLevel.Equals(RiskLevel.Low.Name, StringComparison.OrdinalIgnoreCase) => 1,
            _ => 0
        };
    }

    /// <summary>
    /// ?? ENHANCED: Updated bulk approval logic with proper enum-based approver validation
    /// </summary>
    private async Task ProcessBulkApprovalConfirmation()
    {
        if (_selectedReportForApproval is null)
        {
            await ShowErrorAsyncNotification("No report selected for approval.");
            return;
        }

        try
        {
            if (string.IsNullOrEmpty(_selectedApprover))
            {
                await ShowErrorAsyncNotification("Please select an authorized approver before proceeding.");
                return;
            }

            // ?? CRITICAL: Verify approver has authority for the highest risk level using enum
            var highestRiskLevel = GetHighestRiskLevelAcrossAllHazards(_selectedReportForApproval);
            var approver = _availableApprovers.FirstOrDefault(a => a.Code == _selectedApprover);

            if (approver is null || !CanApproveRiskLevel(approver, highestRiskLevel))
            {
                var riskLevelDisplay = highestRiskLevel switch
                {
                    _ when highestRiskLevel == RiskLevel.Critical.Name => RiskLevel.Critical.Name,
                    _ when highestRiskLevel == RiskLevel.High.Name => RiskLevel.High.Name,
                    _ when highestRiskLevel == RiskLevel.Medium.Name => RiskLevel.Medium.Name,
                    _ when highestRiskLevel == RiskLevel.Low.Name => RiskLevel.Low.Name,
                    _ => "Unknown"
                };

                await ShowErrorAsyncNotification($"Selected approver does not have sufficient authority to approve {riskLevelDisplay} risk level mitigations.");
                return;
            }

            _logger.LogInformation("Bulk approval authorized: {ApproverName} ({ApproverCode}) approving {RiskLevel} risk mitigations for report {ReportId}",
                $"{approver.FirstName?.Value} {approver.LastName?.Value}", _selectedApprover, highestRiskLevel, _selectedReportForApproval.ReportId);

            await BulkApproveAllMitigationsForReport(_selectedReportForApproval.ReportId, approver.DisplayName); //_selectedApprover);
            await CloseBulkApprovalConfirmation();
        }
        finally
        {
            await ReleaseActiveRecordLockAsync("BulkApprovalCompleted");
        }
    }

    /// <summary>
    /// ?? ENHANCED: Updated bulk approval logic with approver validation
    /// </summary>
    private async Task CloseBulkApprovalConfirmation()
    {
        await ReleaseActiveRecordLockAsync("BulkApprovalDialogClosed");
        _showBulkApprovalDialog = false;
        _selectedReportForApproval = null;
        _selectedApprover = null;
        StateHasChanged();
    }

    #endregion

    #region Description Modal Methods

    /// <summary>
    /// Show description modal with full hazard description
    /// </summary>
    private async Task ShowDescriptionDialog(ReportProcessingSummary report)
    {
        try
        {
            if (!await TryAcquireRecordLockAsync(report?.ReportId, "DescriptionOpen"))
            {
                return;
            }

            _selectedDescription = report.HazardDescription ?? "No description available";
            _selectedReportId = report.ReportId ?? "Unknown";
            _showDescriptionModal = true;
            StateHasChanged();

            _logger.LogInformation("Showing description modal for report {ReportId}", report.ReportId);
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("DescriptionOpenFailed");
            _logger.LogError(ex, "Error showing description modal for report {ReportId}", report.ReportId);
            await _notificationHelper.ShowErrorAsync("Error showing description details");
        }
    }

    /// <summary>
    /// Close description modal
    /// </summary>
    private async Task CloseDescriptionModal()
    {
        await ReleaseActiveRecordLockAsync("DescriptionClosed");
        _showDescriptionModal = false;
        _selectedDescription = string.Empty;
        _selectedReportId = string.Empty;
        StateHasChanged();
    }

    #endregion

    public class ApproverOption
    {
        public string Code { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string AuthorityLevel { get; set; } = string.Empty;
        public string RiskApprovalAuthority { get; set; } = string.Empty;
        public string Organization { get; set; } = string.Empty;
        public string Position { get; set; } = string.Empty;

        public static ApproverOption FromUser(SMSOrganizationalUser user)
        {
            return new ApproverOption
            {
                Code = user.Code,
                DisplayName = $"{user.FirstName?.Value} {user.LastName?.Value} ({user.OrganizationLevel.Value})",
                AuthorityLevel = user.AuthorityLevel?.ToString() ?? "Not specified",
                RiskApprovalAuthority = user.RiskApprovalAuthority ?? "Not specified",
                Organization = SMSOrganization.FromValue(user.Organization ?? string.Empty)?.Name
                    ?? user.Organization
                    ?? "Not specified",
                Position = user.Position ?? "Not specified"
            };
        }
    }

    
}



