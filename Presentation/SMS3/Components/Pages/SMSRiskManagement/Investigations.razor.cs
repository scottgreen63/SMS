
using SMS_Application.Interfaces;
using SMS_Application.Common;
using SMS_Application.Services;
using SMS_Domain.Enums;
using SMS_Domain.Errors;
using SMS_Domain.Events;
using System.Text.Json;

using SMS_Shared.Configuration;

using SMS3.Components.Shared;
using SMS3.Components.Shared.UIHelpers;
using SMS3.Configuration.Extensions;
using SMS3.Hubs.Contracts;

namespace SMS3.Components.Pages.SMSRiskManagement;

public partial class Investigations : ComponentBase, IDisposable
{
    #region Helper Classes
   
    #endregion

    #region Injected Services
    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;
    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private NavigationManager _navigation { get; set; } = default!;
    [Inject] private IBaseEventBus _eventBus { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;
    [Inject] private ILiveUpdatesPublisher _liveUpdatesPublisher { get; set; } = default!;
    [Inject] private IRecordLockLeaseCoordinator _recordLockLeaseCoordinator { get; set; } = default!;
    [Inject] private IConfiguration _configuration { get; set; } = default!;

    [Inject] private ILogger<Investigations> _logger { get; set; } = default!;
    [Inject] private DialogService _dialogService { get; set; } = default!;
    #endregion

    #region Parameters
    [Parameter] public string InvestigationId { get; set; } = default!;
    [Parameter] public string? HazardId { get; set; }
    [SupplyParameterFromQuery(Name = "returnTo")]
    public string? ReturnTo { get; set; }
    #endregion

    #region State Properties
    private bool IsLoading { get; set; } = true;
    private bool IsSaving { get; set; } = false;
    private int selectedTabIndex { get; set; } = 0;
    private bool showDecisionForm { get; set; } = false;

    // Custom confirmation modal properties for Return to Validation
    private bool _showReturnToValidationModal = false;
    private string _returnToValidationMessage = string.Empty;
    private InvestigationEditableState? _originalInvestigationState;
    private string _activeInvestigationLockKey = string.Empty;
    private string _activeReportGraphLockKey = string.Empty;
    private string _lockOwnerToken = string.Empty;
    private bool _isNavigatingAway;

    private string InvestigationStatusId { get; set; } = string.Empty;

    public Investigation? InvestigationEntity { get; set; }
    public List<Interview> Interviews { get; set; } = new();
    public List<SMSApplicationUser> AvailableInvestigators { get; set; } = new();
    public List<HazardFile> EvidenceFiles { get; set; } = new();
    #endregion

    #region Child Component References
    private SMS3.Components.Pages.SMSRiskManagement.Components.InterviewsManager? _interviewsManager;
    private SMS3.Components.Pages.SMSRiskManagement.Components.EvidenceFilesManager? _evidenceFilesManager;
    #endregion

    #region Dropdown Options
   
    private List<DropdownOption> StatusOptions
    {
        get
        {
            return InvestigationStatus.GetAllValues()
                .OrderBy(dept => dept.Name)
                .Select(dept => new DropdownOption
                {
                    Text = dept.Name,
                    Value = dept.Value
                })
                .ToList();
        }
    }
    
    
    private readonly List<DropdownOption> _decisionTypeOptions = DropdownHelper.GetInvestigationDecisionOptions();
    #endregion

    #region Lifecycle Methods
    protected override async Task OnInitializedAsync()
    {

        await LoadInvestigationData();
        if (!await TryAcquireInvestigationLockAsync("Open"))
        {
            await _notificationHelper.ShowWarningAsync("This investigation is currently being edited by another session.");
            _navigation.NavigateToSecure("/SMSListings/Investigations");
            return;
        }

        await LoadAvailableInvestigators();
        await LoadInterviews();
        await LoadEvidenceFiles();
    }

    public void Dispose()
    {
        _recordLockLeaseCoordinator.StopHeartbeat(BuildCurrentSessionKey());
        if (!string.IsNullOrWhiteSpace(_activeInvestigationLockKey))
        {
            _ = InvokeAsync(() => ReleaseActiveInvestigationLockAsync("NavigationAway"));
        }
    }

    private static string BuildInvestigationLockKey(string investigationCode)
    {
        return $"Investigation:{investigationCode?.Trim()}";
    }

    private static string BuildReportGraphLockKey(string reportCode)
    {
        return LiveUpdateRecordLock.BuildKey(reportCode);
    }

    private async Task<bool> TryAcquireInvestigationLockAsync(string action)
    {
        if (string.IsNullOrWhiteSpace(InvestigationId))
        {
            return false;
        }

        var lockKey = BuildInvestigationLockKey(InvestigationId);
        if (RecordLockStateStore.IsLockKeyLocked(lockKey))
        {
            return false;
        }

        _activeInvestigationLockKey = lockKey;
        await _recordLockLeaseCoordinator.OnLockAcquiredAsync(
            BuildCurrentSessionKey(),
            lockKey,
            _currentUserService?.UserCode,
            PublishInvestigationLockAsync,
            action);
        return true;
    }

    private async Task ReleaseActiveInvestigationLockAsync(string action)
    {
        var investigationLockKey = _activeInvestigationLockKey;
        if (string.IsNullOrWhiteSpace(investigationLockKey) && !string.IsNullOrWhiteSpace(InvestigationId))
        {
            investigationLockKey = BuildInvestigationLockKey(InvestigationId);
        }

        var reportGraphLockKey = _activeReportGraphLockKey;
        if (string.IsNullOrWhiteSpace(reportGraphLockKey) && !string.IsNullOrWhiteSpace(InvestigationEntity?.ReportCode))
        {
            reportGraphLockKey = BuildReportGraphLockKey(InvestigationEntity.ReportCode);
        }

        if (string.IsNullOrWhiteSpace(investigationLockKey) && string.IsNullOrWhiteSpace(reportGraphLockKey))
        {
            return;
        }

        _activeInvestigationLockKey = string.Empty;
        _activeReportGraphLockKey = string.Empty;

        if (!string.IsNullOrWhiteSpace(investigationLockKey))
        {
            await ReleaseLockKeyAsync(investigationLockKey, action);
        }

        if (!string.IsNullOrWhiteSpace(reportGraphLockKey)
            && !string.Equals(reportGraphLockKey, investigationLockKey, StringComparison.OrdinalIgnoreCase)
            && ShouldReleaseReportGraphLock(reportGraphLockKey))
        {
            await ReleaseLockKeyAsync(reportGraphLockKey, action);
        }
    }

    private bool ShouldReleaseReportGraphLock(string lockKey)
    {
        if (string.IsNullOrWhiteSpace(lockKey) || string.IsNullOrWhiteSpace(_currentUserService?.UserCode))
        {
            return false;
        }

        var activeLock = RecordLockStateStore.GetActiveLocks()
            .FirstOrDefault(x => string.Equals(x.LockKey, lockKey, StringComparison.OrdinalIgnoreCase));

        return activeLock is not null
               && string.Equals(activeLock.LockedByUserCode, _currentUserService.UserCode, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ReleaseLockKeyAsync(string lockKey, string action)
    {
        try
        {
            await _recordLockLeaseCoordinator.OnLockReleasedAsync(
                BuildCurrentSessionKey(),
                lockKey,
                _currentUserService?.UserCode,
                PublishInvestigationLockAsync,
                action);
        }
        finally
        {
            RecordLockStateStore.SetReleased(lockKey);
        }
    }

    private async Task PublishInvestigationLockAsync(string lockKey, bool isLocked, string action)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = nameof(Investigations),
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action, _currentUserService?.UserCode),
            EntityType = nameof(Investigation),
            EntityCode = lockKey
        });
    }

    private string BuildCurrentSessionKey()
    {
        if (string.IsNullOrWhiteSpace(_lockOwnerToken))
        {
            _lockOwnerToken = $"investigations:{_currentUserService?.UserCode}:{GetHashCode()}";
        }

        return _lockOwnerToken;
    }

    #endregion

        #region Data Loading
    private async Task LoadInvestigationData()
    {
        try
        {
            IsLoading = true;

            if (string.IsNullOrWhiteSpace(InvestigationId))
            {
                await _notificationHelper.ShowErrorAsync("Investigation ID is required");
                _logger.LogError("Investigation ID is null or empty");
                _navigation.NavigateToSecure("/SMSListings/Investigations");
                return;
            }

            _logger.LogInformation("Loading investigation: {InvestigationId} with HazardId: {HazardId}", InvestigationId, HazardId);

            // Use direct query instead of loading all investigations
            // Using the string-based overload since the InvestigationID version has interface issues
            var investigationQuery = new GetInvestigationByCodeQuery(new InvestigationID(InvestigationId));
            var investigationResult = await _mediator.SendAsync(investigationQuery, CancellationToken.None);

            if (investigationResult.IsSuccess && investigationResult.Value is not null)
            {

                InvestigationEntity = investigationResult.Value;
                InvestigationStatusId = InvestigationEntity.Status.Value;
                
                // Log the loaded AssignedInvestigatorId
                _logger.LogInformation("Loaded investigation with AssignedInvestigatorId: {AssignedId}", InvestigationEntity.AssignedInvestigatorId ?? "NULL");
                
                // Only set to UNKNOWN if DecisionType is null or empty
                if (string.IsNullOrEmpty(InvestigationEntity.DecisionType))
                {
                    InvestigationEntity.DecisionType = "UNKNOWN";
                }

                _logger.LogInformation("Successfully loaded investigation: {Code} with Status: {Status}",InvestigationEntity.Code, InvestigationEntity.Status);
                _originalInvestigationState = CaptureCurrentInvestigationState();
            }
            else
            {
                _logger.LogError("Investigation {InvestigationId} not found: {Error}",InvestigationId, investigationResult.Error?.Message);
                await _notificationHelper.ShowErrorAsync($"Investigation not found: {investigationResult.Error?.Message}");
                _navigation.NavigateToSecure("/SMSListings/Investigations");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading investigation data");
            await _notificationHelper.ShowErrorAsync("Error loading investigation data");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadAvailableInvestigators()
    {
        try
        {
            var investigatorsGroupCode = _configuration.GetInvestigatorsGroupCode();
            if (string.IsNullOrWhiteSpace(investigatorsGroupCode))
            {
                _logger.LogWarning("ApplicationGroups:InvestigatorsGroup is not configured. Investigator options cannot be populated.");
                AvailableInvestigators = new List<SMSApplicationUser>();
                return;
            }

            var usersQuery = new GetUsersByApplicationGroupCodeQuery(investigatorsGroupCode);

            var usersResult = await _mediator.SendAsync(usersQuery, CancellationToken.None);

            if (usersResult.IsSuccess && usersResult.Value is not null)
            {
                AvailableInvestigators = usersResult.Value.ToList();
                _logger.LogInformation("Loaded {Count} available investigators", AvailableInvestigators.Count);
                
                // Log the current AssignedInvestigatorId for debugging
                _logger.LogInformation("Current AssignedInvestigatorId: {AssignedId}", InvestigationEntity?.AssignedInvestigatorId ?? "NULL");
                
                // Verify if the assigned investigator exists in the list
                if (!string.IsNullOrEmpty(InvestigationEntity?.AssignedInvestigatorId))
                {
                    var assignedInvestigator = AvailableInvestigators.FirstOrDefault(i => i.Code == InvestigationEntity.AssignedInvestigatorId);
                    if (assignedInvestigator is not null)
                    {
                        _logger.LogInformation("Found assigned investigator: {Name} ({Code})", assignedInvestigator.DisplayName, assignedInvestigator.Code);
                    }
                    else
                    {
                        _logger.LogWarning("Assigned investigator {AssignedId} not found in available investigators list", InvestigationEntity.AssignedInvestigatorId);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load available investigators");
        }
    }

    private async Task LoadInterviews()
    {
        try
        {
            var interviewsQuery = new GetAllInterviewsQuery();
            var interviewsResult = await _mediator.SendAsync(interviewsQuery, CancellationToken.None);

            if (interviewsResult.IsSuccess && interviewsResult.Value is not null)
            {
                Interviews = interviewsResult.Value
                    .Where(i => i.InvestigationCode.Trim() == InvestigationEntity?.Code)
                    .ToList();

                _logger.LogInformation("Loaded {Count} interviews for investigation", Interviews.Count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load interviews");
        }
    }

    private async Task LoadEvidenceFiles()
    {
        try
        {
            if (InvestigationEntity?.HazardCode is not null)
            {
                // Load ALL files for this hazard, not just those with HazardCategory = "Evidence"
                // This will include both files uploaded during initial reporting and investigation
                var filesQuery = new GetHazardFilesByHazardCodeQuery(InvestigationEntity.HazardCode, false, null);
                var filesResult = await _mediator.SendAsync(filesQuery, CancellationToken.None);

                if (filesResult.IsSuccess && filesResult.Value is not null)
                {
                    EvidenceFiles = filesResult.Value
                        .Where(f => f.IsActive) // Only show active files
                        .OrderByDescending(f => f.UploadedDate)
                        .ToList();

                    _logger.LogInformation("Loaded {Count} evidence files for hazard {HazardCode}",
                        EvidenceFiles.Count, InvestigationEntity.HazardCode);
                }
                else
                {
                    EvidenceFiles = new List<HazardFile>();
                    _logger.LogWarning("No evidence files found for hazard {HazardCode}: {Error}",
                        InvestigationEntity.HazardCode, filesResult.Error?.Message);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load evidence files for hazard {HazardCode}", InvestigationEntity?.HazardCode);
            EvidenceFiles = new List<HazardFile>();
        }
    }
    #endregion

    #region Investigation Actions
    private async Task<bool> SaveInvestigation()
    {
        try
        {
            if (InvestigationEntity is null)
            {
                return false;
            }

            IsSaving = true;
            StateHasChanged();

            var previousAssignedInvestigatorId = _originalInvestigationState?.AssignedInvestigatorId;
            var assignedInvestigatorChanged = HasAssignedInvestigatorChanged(previousAssignedInvestigatorId, InvestigationEntity.AssignedInvestigatorId);

            InvestigationEntity.UpdatedBy = _currentUserService?.UserCode;
            InvestigationEntity.UpdatedDate = DateTime.Now;

            if(InvestigationEntity.Status == InvestigationStatus.InvestigationComplete)
            {
                InvestigationEntity.CompletedDate = DateTime.Now;
            }

            var updateCommand = new UpdateInvestigationCommand(InvestigationEntity);
            using var saveTimeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var result = await _mediator.SendAsync(updateCommand, saveTimeoutCts.Token);

            if (result.IsSuccess)
            {
                _ = _notificationHelper.ShowSuccessAsync("Investigation updated successfully");
                _logger.LogInformation("Investigation {Code} updated successfully", InvestigationEntity.Code);
                InvestigationEntity = result.Value ?? InvestigationEntity;
                InvestigationStatusId = InvestigationEntity.Status?.Value ?? InvestigationStatusId;
                if (string.IsNullOrWhiteSpace(InvestigationEntity.DecisionType))
                {
                    InvestigationEntity.DecisionType = "UNKNOWN";
                }

                if (assignedInvestigatorChanged)
                {
                    var assignmentNotificationQueued = await QueueInvestigatorAssignmentNotificationAsync(InvestigationEntity, previousAssignedInvestigatorId);
                    if (!assignmentNotificationQueued)
                    {
                        _ = _notificationHelper.ShowWarningAsync("Investigator assignment was saved, but notification email could not be queued.");
                    }
                }

                _originalInvestigationState = CaptureCurrentInvestigationState();
                return true;
            }
            else
            {
                await _notificationHelper.ShowErrorAsync($"Failed to update investigation: {result.Error?.Message}");
                _logger.LogError("Failed to update investigation {Code}: {Error}",
                    InvestigationEntity.Code, result.Error?.Message);
                return false;
            }
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogWarning(ex, "Investigation save timed out for {Code}", InvestigationEntity?.Code);
            await _notificationHelper.ShowErrorAsync("Save Changes timed out. Please try again.");
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving investigation");
            await _notificationHelper.ShowErrorAsync("Error saving investigation");
            return false;
        }
        finally
        {
            IsSaving = false;
            StateHasChanged();
        }
    }

    private async Task CompleteInvestigation()
    {
        if (InvestigationEntity is null) return;

        try
        {
            // Validate that decision is recorded
            if (!InvestigationEntity.HasDecision)
            {
                await _notificationHelper.ShowErrorAsync("Investigation decision must be recorded before completion");
                return;
            }

            // Check for incomplete interviews before allowing investigation completion
            var incompleteInterviews = await ValidateInterviewsComplete();
            if (incompleteInterviews.Any())
            {
                var incompleteCount = incompleteInterviews.Count;
                var incompleteList = string.Join(", ", incompleteInterviews.Select(i => $"{i.Code} ({i.Status.Name})"));
                
                await _notificationHelper.ShowErrorAsync($"Cannot complete investigation. {incompleteCount} interview(s) are still incomplete: {incompleteList}. Please complete or close all interviews first.");
                
                // Switch to interviews tab to show the incomplete interviews
                selectedTabIndex = 1; // Assuming interviews tab is index 1
                StateHasChanged();
                return;
            }

            var confirmed = await _dialogService.Confirm(
                "Are you sure you want to complete this investigation? This action cannot be undone.",
                "Complete Investigation",
                new ConfirmOptions() { OkButtonText = "Yes, Complete", CancelButtonText = "Cancel" });

            if (confirmed == true)
            {
                InvestigationEntity.Status = InvestigationStatus.InvestigationComplete;
                var saved = await SaveInvestigation();
                if (!saved)
                {
                    return;
                }

                await _notificationHelper.ShowSuccessAsync("Investigation completed successfully");

                // Navigate based on decision type
                await HandleInvestigationCompletion();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error completing investigation");
            await _notificationHelper.ShowErrorAsync($"Error completing investigation: {ex.Message}");
        }
    }

    private async Task HandleInvestigationCompletion()
    {
        if (InvestigationEntity?.DecisionType is null) return;

        var nextStepMessage = "Next Step...";

        await _dialogService.Alert(nextStepMessage, "Investigation Completed", new AlertOptions() { OkButtonText = "OK" });

        // Navigate based on decision
        switch (InvestigationEntity.DecisionType)
        {
            case "EscalateToRiskAssessment":
                // Navigate back to validation workflow
                if (!string.IsNullOrEmpty(InvestigationEntity.HazardCode))
                {
                    // ?? SECURE NAVIGATION - Navigate to Report Validation with encrypted URL
                    await ReleaseActiveInvestigationLockAsync("InvestigationCompleted");
                    _navigation.NavigateToSecure($"/SMSRiskManagement/ReportValidation/{InvestigationEntity.ReportCode}");
                }
                break;
        }
    }

    
    private async Task HandleSave()
    {
        if (InvestigationEntity is null) return;

        if (!IsInvestigationDirty())
        {
            return;
        }

        try
        {
            InvestigationEntity.DecisionDate = DateTime.Now;
            if (string.IsNullOrWhiteSpace(InvestigationEntity.DecisionType) )
            {
                await _notificationHelper.ShowErrorAsync("Decision type, rationale, and decision maker are required");
                return;
            }
                        
            InvestigationEntity.DecisionMaker = _currentUserService.UserCode;
            InvestigationEntity.Status = InvestigationStatus.FromValue(InvestigationStatusId) ?? InvestigationStatus.StatusUnknown;

            // Check if user is trying to set status to complete
            if (InvestigationEntity.Status == InvestigationStatus.InvestigationComplete)
            {
                // Validate that all interviews are completed before allowing investigation completion
                var incompleteInterviews = await ValidateInterviewsComplete();
                if (incompleteInterviews.Any())
                {
                    var incompleteCount = incompleteInterviews.Count;
                    var incompleteList = string.Join(", ", incompleteInterviews.Select(i => $"{i.Code} ({i.Status.Name})"));
                    
                    await _notificationHelper.ShowErrorAsync($"Cannot set investigation status to Complete. {incompleteCount} interview(s) are still incomplete: {incompleteList}. Please complete or close all interviews first.");
                    
                    // Reset the status back to previous value
                    InvestigationStatusId = InvestigationEntity.Status.Value;
                    
                    // Switch to interviews tab to show the incomplete interviews
                    selectedTabIndex = 1; // Assuming interviews tab is index 1
                    StateHasChanged();
                    return;
                }
            }

            if (InvestigationEntity.Status != InvestigationStatus.InvestigationComplete)
            {
                InvestigationEntity.DecisionType = "UNDER_REVIEW";
            }

            // Handle special workflow for "Return to Validation" decision
            if (InvestigationEntity.DecisionType == "RETURN_TO_VALIDATION")
            {
                // Show confirmation modal instead of directly calling HandleReturnToValidation
                _returnToValidationMessage = BuildReturnToValidationConfirmationMessage();
                _showReturnToValidationModal = true;
                StateHasChanged();
                return; // Exit here to wait for user confirmation
            }
            else
            {
                // For other decisions, just save normally
                var saved = await SaveInvestigation();
                if (!saved)
                {
                    return;
                }

                showDecisionForm = false;
                await NavigateToListings();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error recording investigation decision");
            await _notificationHelper.ShowErrorAsync($"Error recording decision: {ex.Message}");
        }
    }

    private async Task HandleReturnToValidation()
    {
        if (InvestigationEntity is null) return;

        try
        {
            // Check for incomplete interviews before allowing investigation completion
            var incompleteInterviews = await ValidateInterviewsComplete();
            if (incompleteInterviews.Any())
            {
                var incompleteCount = incompleteInterviews.Count;
                var incompleteList = string.Join(", ", incompleteInterviews.Select(i => $"{i.Code} ({i.Status.Name})"));
                
                await _notificationHelper.ShowErrorAsync($"Cannot complete investigation and return to validation. {incompleteCount} interview(s) are still incomplete: {incompleteList}. Please complete or close all interviews first.");
                
                // Switch to interviews tab to show the incomplete interviews
                selectedTabIndex = 1; // Assuming interviews tab is index 1
                StateHasChanged();
                return;
            }
            
            // Step 1: Complete the investigation (set status to Completed)
            InvestigationEntity.Status = InvestigationStatus.InvestigationComplete;

            // Step 2: Save the completed investigation
            var saved = await SaveInvestigation();
            if (!saved)
            {
                return;
            }

            // Step 3: Find and reset the existing ReportValidation
            if (!string.IsNullOrEmpty(InvestigationEntity.ReportCode))
            {
                await ResetReportValidation(InvestigationEntity.ReportCode);
            }
            else if (!string.IsNullOrEmpty(InvestigationEntity.HazardCode))
            {
                
                var hazardQuery = new GetAllHazardsQuery();
                var hazardResult = await _mediator.SendAsync(hazardQuery, CancellationToken.None);

                if (hazardResult.IsSuccess && hazardResult.Value is not null)
                {
                    var hazard = hazardResult.Value.FirstOrDefault(h => h.Code == InvestigationEntity.HazardCode);

                    if (hazard is not null && !string.IsNullOrEmpty(hazard.ReportCode))
                    {
                        
                        await ResetReportValidation(hazard.ReportCode);
                    }
                    else
                    {
                        _logger.LogError("Could not find ReportCode for Investigation {Code} with HazardCode {HazardCode}",
                            InvestigationEntity.Code, InvestigationEntity.HazardCode);
                        await _notificationHelper.ShowErrorAsync("Error: Could not find associated report for validation reset. Please contact administrator.");
                        return;
                    }
                }
                else
                {
                    _logger.LogError("Could not load hazards for Investigation {Code} with HazardCode {HazardCode}",
                        InvestigationEntity.Code, InvestigationEntity.HazardCode);
                    await _notificationHelper.ShowErrorAsync("Error: Could not find associated report for validation reset. Please contact administrator.");
                    return;
                }
            }
            else
            {
                _logger.LogError("Cannot reset ReportValidation: Investigation {Code} has no ReportCode or HazardCode", InvestigationEntity.Code);
                await _notificationHelper.ShowErrorAsync("Warning: Investigation has no associated report code or hazard code. Manual validation reset may be required.");
            }

            showDecisionForm = false;
            await PublishReportReturnedToValidationLiveUpdateAsync(InvestigationEntity.ReportCode, "Investigations.ReturnToValidation");
            await _notificationHelper.ShowSuccessAsync("Investigation completed and returned to validation workflow");

            // Show completion dialog with next steps
            var message = "Investigation has been completed and the report has been returned to the validation workflow.\n\n";

            await _dialogService.Alert(message, "Returned to Validation", new AlertOptions() { OkButtonText = "OK" });

            // Navigate to validations listing to show where the report went
            // ?? SECURE NAVIGATION - Navigate to Report Validation with encrypted URL
            await ReleaseActiveInvestigationLockAsync("ReturnedToValidation");
            _navigation.NavigateToSecure($"/SMSRiskManagement/ReportValidation/{InvestigationEntity.ReportCode}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in Return to Validation workflow for Investigation: {Code}", InvestigationEntity.Code);
            await _notificationHelper.ShowErrorAsync($"Error processing return to validation: {ex.Message}");
        }
    }
    private async Task ResetReportValidation(string reportCode)
    {
        try
        {
            _logger.LogInformation("Resetting ReportValidation for ReportCode: {ReportCode}", reportCode);
            var reportId = new ReportID(reportCode);

            
            var queryHazard = new GetHazardsByReportCodeQuery(new ReportID(reportCode));
            var hazardResult = await _mediator.SendAsync(queryHazard, CancellationToken.None);

            if (hazardResult.IsSuccess && hazardResult.Value is not null) 
            {
                var hazards = hazardResult.Value;
                foreach (Hazard hazard in hazards) 
                {
                    hazard.HazardRiskLevel = RiskLevel.Unkonwn;
                    hazard.InitialAverageScore = 0; 
                    hazard.ResidualAverageScore = 0;
                    hazard.ResidualRiskMatrixCode = "TBD";
                    hazard.InitialRiskMatrixCode = "TBD";
                    var cmdHazardReset = new ResetHazardScoresCommand(hazard);
                    var hazardResetResult = await _mediator.SendAsync(cmdHazardReset, CancellationToken.None);

                    if (!hazardResetResult.IsSuccess)
                    {
                        throw new InvalidOperationException($"Failed to reset hazard scores for {hazard.Code}: {hazardResetResult.Error?.Message}");
                    }

                   
                }
            }

            var validationQuery = new GetReportValidationByReportIdQuery(reportId);
            var validationResult = await _mediator.SendAsync(validationQuery, CancellationToken.None);
            if (validationResult.IsSuccess && validationResult.Value is not null)
            {
                var validation = validationResult.Value;
                var cmd = new ResetReportValidationCommand(new ReportValidationID(validation.Code));
                var cmdResult = await _mediator.SendAsync(cmd, CancellationToken.None);

                if (cmdResult.IsSuccess)
                {
                    bool flowControl = await UpdateReportStatus(reportCode, ReportStatus.ReadyForProcessing);
                    if (!flowControl)
                    {
                        throw new Exception($"Failed to Update Report Status during Create new Risk Assessment: {DomainErrors.ReportValidationError.CreateFailed.Message}");
                    }

                    _logger.LogInformation("Successfully reset ReportValidation {ValidationCode} for ReportCode: {ReportCode}", validation.Code, reportCode);
                }
                else
                {
                    throw new InvalidOperationException($"Failed to reset ReportValidation: {cmdResult.Error?.Message}");
                }
            }
            else
            {
                _logger.LogWarning("No ReportValidation found for ReportCode: {ReportCode}. Creating new validation...", reportCode);
                // If no existing validation found, create a new one
                await CreateNewReportValidation(reportCode);
            }

        }
        catch (Exception ex) 
        {
            _logger.LogError(ex, "Error resetting ReportValidation for ReportCode: {ReportCode}", reportCode);
            throw; // Re-throw to be handled by the calling method
        }
    }

    private async Task CreateNewReportValidation(string reportCode)
    {
        try
        {
            _logger.LogInformation("Creating new ReportValidation for ReportCode: {ReportCode}", reportCode);

            // Get the report details first
            var reportQuery = new GetReportByCodeQuery(new ReportID(reportCode));
            var reportResult = await _mediator.SendAsync(reportQuery, CancellationToken.None);

            if (reportResult.IsSuccess && reportResult.Value is not null)
            {
                var report = reportResult.Value;

                // Create new ReportValidation using the static factory method
                var validation = SMS_Domain.Entities.ReportValidation.Create(reportCode, _currentUserService.UserCode);
                validation.ValidationComments = $"Created from Investigation return to validation workflow on {DateTime.Now:yyyy-MM-dd HH:mm}";

                var createCommand = new CreateReportValidationCommand(validation);
                var createResult = await _mediator.SendAsync(createCommand, CancellationToken.None);

                if (createResult.IsSuccess)
                {

                    bool flowControl = await UpdateReportStatus(reportCode, ReportStatus.NeedsValidation);
                    if (!flowControl)
                    {
                        throw new Exception($"Failed to Update Report Status during Create new Risk Assessment: {DomainErrors.ReportValidationError.CreateFailed.Message}");
                    }

                    _logger.LogInformation("Successfully created new ReportValidation {ValidationCode} for ReportCode: {ReportCode}",
                        createResult.Value.Code, reportCode);
                }
                else
                {
                    _logger.LogError("Failed to create new ReportValidation for ReportCode: {ReportCode}, Error: {Error}",
                        reportCode, createResult.Error?.Message);
                    throw new InvalidOperationException($"Failed to create new ReportValidation: {createResult.Error?.Message}");
                }
            }
            else
            {
                throw new InvalidOperationException($"Report {reportCode} not found, cannot create validation");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating new ReportValidation for ReportCode: {ReportCode}", reportCode);
            throw;
        }
    }
    #endregion

    private async Task<bool> UpdateReportStatus(string reportcode, ReportStatus status)
    {
        var updatestatuscmd = new UpdateReportStatusCommand(reportcode, status, _currentUserService.UserCode);
        var getupdateResult = await _mediator.SendAsync(updatestatuscmd, CancellationToken.None);
        if (!getupdateResult.IsSuccess)
        {
            await _notificationHelper.ShowErrorAsync($"Report{reportcode} Status Was not Updated");
            return false;
        }
        return true;
    }

    private static bool HasAssignedInvestigatorChanged(string? previousAssignedInvestigatorId, string? currentAssignedInvestigatorId)
    {
        var previous = previousAssignedInvestigatorId?.Trim() ?? string.Empty;
        var current = currentAssignedInvestigatorId?.Trim() ?? string.Empty;

        return !string.Equals(previous, current, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> QueueInvestigatorAssignmentNotificationAsync(Investigation investigation, string? previousAssignedInvestigatorId)
    {
        try
        {
            if (investigation is null || string.IsNullOrWhiteSpace(investigation.Code))
            {
                _logger.LogWarning("Skipping investigator assignment notification because investigation context is missing.");
                return false;
            }

            var assignedInvestigatorCode = investigation.AssignedInvestigatorId?.Trim();
            if (string.IsNullOrWhiteSpace(assignedInvestigatorCode))
            {
                _logger.LogWarning("Skipping investigator assignment notification for {InvestigationCode}: no investigator is assigned.", investigation.Code);
                return false;
            }

            var (toRecipients, ccRecipients) = await BuildInvestigationNotificationRecipientsAsync(assignedInvestigatorCode);
            if (toRecipients.Count == 0)
            {
                _logger.LogWarning("Investigator assignment notification skipped for {InvestigationCode}: assigned investigator ContactEmail could not be resolved.", investigation.Code);
                return false;
            }

            var assignedInvestigatorLabel = ResolveInvestigatorDisplayName(assignedInvestigatorCode);
            var previousInvestigatorLabel = ResolveInvestigatorDisplayName(previousAssignedInvestigatorId);
            var smartLabel = string.IsNullOrWhiteSpace(assignedInvestigatorLabel)
                ? "SMS Investigation Assigned"
                : $"SMS Investigation Assigned to {assignedInvestigatorLabel}";

            var cancelledCount = await CancelSupersededPendingInvestigatorAssignmentNotificationsAsync(investigation);
            if (cancelledCount > 0)
            {
                _logger.LogInformation(
                    "Cancelled {CancelledCount} pending investigator assignment notification(s) for report {ReportCode} and investigation {InvestigationCode} before queueing latest assignment event.",
                    cancelledCount,
                    investigation.ReportCode,
                    investigation.Code);
            }

            var subject = $"SMS Investigation Assigned - {investigation.Code} / {(investigation.HazardCode ?? string.Empty)}";
            var body = BuildInvestigatorAssignmentEmailHtml(investigation, assignedInvestigatorLabel, previousInvestigatorLabel);

            var emailEvent = new EmailNotificationEvent(
                toRecipients: toRecipients,
                subject: subject,
                body: body,
                isHtmlContent: true,
                reportId: investigation.ReportCode ?? string.Empty,
                workflowType: "InvestigationCreatedFromValidation",
                relatedEntityType: "Investigation",
                relatedEntityId: investigation.Code,
                ccRecipients: ccRecipients,
                emailMetadata: new Dictionary<string, object>
                {
                    { "ReportCode", investigation.ReportCode ?? string.Empty },
                    { "HazardCode", investigation.HazardCode ?? string.Empty },
                    { "InvestigationCode", investigation.Code },
                    { "IsExistingInvestigation", true },
                    { "LeadInvestigatorUserCode", assignedInvestigatorCode },
                    { "PreviousLeadInvestigatorUserCode", previousAssignedInvestigatorId?.Trim() ?? string.Empty },
                    { "SmartLabel", smartLabel },
                    { "AllowDirectToRecipients", true }
                });

            var executionMode = ResolveInvestigationNotificationExecutionMode();
            var publishResult = await _eventBus.PublishIntegrationEventAsync(emailEvent, executionMode, CancellationToken.None);
            if (publishResult.IsFailure)
            {
                _logger.LogWarning(
                    "Failed to queue investigator assignment notification for {InvestigationCode}: {Error}",
                    investigation.Code,
                    publishResult.Error?.Message ?? "Unknown queue error");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error while queueing investigator assignment notification for investigation {InvestigationCode}", investigation?.Code);
            return false;
        }
    }

    private async Task<int> CancelSupersededPendingInvestigatorAssignmentNotificationsAsync(Investigation investigation)
    {
        if (investigation is null
            || string.IsNullOrWhiteSpace(investigation.ReportCode)
            || string.IsNullOrWhiteSpace(investigation.Code))
        {
            return 0;
        }

        var pendingResult = await _mediator.SendAsync(
            new GetQueuedEventsQuery(QueuedEventStatus.Pending, EventCategory.IntegrationEvent, 5000),
            CancellationToken.None);

        if (pendingResult.IsFailure || pendingResult.Value is null)
        {
            _logger.LogWarning(
                "Unable to query pending integration events while pruning investigator assignment notifications for report {ReportCode} investigation {InvestigationCode}: {Error}",
                investigation.ReportCode,
                investigation.Code,
                pendingResult.Error?.Message ?? "Unknown error");
            return 0;
        }

        var matchingQueueCodes = pendingResult.Value
            .Where(x => IsSupersededInvestigatorAssignmentNotification(x, investigation))
            .Select(x => x.QueueCode)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (matchingQueueCodes.Count == 0)
        {
            return 0;
        }

        var cancelledCount = 0;
        var cancelledBy = string.IsNullOrWhiteSpace(_currentUserService?.UserCode)
            ? "InvestigationReassignment"
            : _currentUserService.UserCode;

        foreach (var queueCode in matchingQueueCodes)
        {
            var cancelResult = await _mediator.SendAsync(new CancelQueuedEventCommand(queueCode, cancelledBy), CancellationToken.None);
            if (cancelResult.IsSuccess)
            {
                cancelledCount++;
            }
            else
            {
                _logger.LogWarning(
                    "Failed to cancel superseded pending investigator assignment queue event {QueueCode} for report {ReportCode} investigation {InvestigationCode}: {Error}",
                    queueCode,
                    investigation.ReportCode,
                    investigation.Code,
                    cancelResult.Error?.Message ?? "Unknown error");
            }
        }

        return cancelledCount;
    }

    private static bool IsSupersededInvestigatorAssignmentNotification(QueuedEvent queuedEvent, Investigation investigation)
    {
        if (queuedEvent is null
            || investigation is null
            || string.IsNullOrWhiteSpace(queuedEvent.QueueCode)
            || !string.Equals(queuedEvent.EventType, SMS_Domain.Enums.EventType.EmailNotification.Value, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(queuedEvent.ReportId?.Trim(), investigation.ReportCode?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(queuedEvent.EventData))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(queuedEvent.EventData);
            var root = doc.RootElement;

            var workflowType = TryGetStringProperty(root, "WorkflowType", "workflowType");
            if (!string.Equals(workflowType?.Trim(), "InvestigationCreatedFromValidation", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var relatedEntityType = TryGetStringProperty(root, "RelatedEntityType", "relatedEntityType");
            if (!string.Equals(relatedEntityType?.Trim(), "Investigation", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var relatedEntityId = TryGetStringProperty(root, "RelatedEntityId", "relatedEntityId");
            if (string.IsNullOrWhiteSpace(relatedEntityId))
            {
                return false;
            }

            return string.Equals(relatedEntityId.Trim(), investigation.Code.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string? TryGetStringProperty(JsonElement root, string primaryPropertyName, string secondaryPropertyName)
    {
        if (root.TryGetProperty(primaryPropertyName, out var primary) && primary.ValueKind == JsonValueKind.String)
        {
            return primary.GetString();
        }

        if (root.TryGetProperty(secondaryPropertyName, out var secondary) && secondary.ValueKind == JsonValueKind.String)
        {
            return secondary.GetString();
        }

        return null;
    }

    private EventExecutionMode ResolveInvestigationNotificationExecutionMode()
    {
        var configuredMode = _configuration.GetValue<string>("NotificationEvents:InvestigationCreatedFromValidation:Channels:Email:ExecutionMode");

        if (Enum.TryParse<EventExecutionMode>(configuredMode, ignoreCase: true, out var executionMode))
        {
            return executionMode;
        }

        _logger.LogWarning(
            "Invalid or missing execution mode for InvestigationCreatedFromValidation email notification: {ConfiguredMode}. Defaulting to Manual.",
            configuredMode ?? "(null)");

        return EventExecutionMode.Manual;
    }

    private async Task<(List<string> ToRecipients, List<string> CcRecipients)> BuildInvestigationNotificationRecipientsAsync(string assignedInvestigatorCode)
    {
        var toRecipients = new List<string>();
        var ccRecipients = new List<string>();

        var investigator = AvailableInvestigators.FirstOrDefault(x => string.Equals(x.Code, assignedInvestigatorCode, StringComparison.OrdinalIgnoreCase));
        var contactEmail = investigator?.ContactEmail?.Trim();

        if (string.IsNullOrWhiteSpace(contactEmail))
        {
            var userResult = await _mediator.SendAsync(new GetSMSApplicationUserByCodeQuery(assignedInvestigatorCode), CancellationToken.None);
            if (userResult.IsSuccess && userResult.Value is not null)
            {
                contactEmail = userResult.Value.ContactEmail?.Trim();
            }
        }

        if (!string.IsNullOrWhiteSpace(contactEmail))
        {
            toRecipients.Add(contactEmail);
        }
        else
        {
            _logger.LogWarning("Assigned investigator {InvestigatorCode} does not have a ContactEmail configured.", assignedInvestigatorCode);
        }

        var investigatorsGroupCode = _configuration.GetInvestigatorsGroupCode();
        if (string.IsNullOrWhiteSpace(investigatorsGroupCode))
        {
            _logger.LogWarning("ApplicationGroups:InvestigatorsGroup is not configured. Investigation notification CC recipient could not be resolved.");
        }
        else
        {
            var groupResult = await _mediator.SendAsync(new GetSMSApplicationGroupByCodeQuery(investigatorsGroupCode), CancellationToken.None);
            if (groupResult.IsSuccess && !string.IsNullOrWhiteSpace(groupResult.Value?.ContactEmail))
            {
                ccRecipients.Add(groupResult.Value.ContactEmail.Trim());
            }
            else
            {
                _logger.LogWarning("Investigators group {GroupCode} does not have a ContactEmail configured.", investigatorsGroupCode);
            }
        }

        return (
            toRecipients
                .Where(token => !string.IsNullOrWhiteSpace(token))
                .Select(token => token.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            ccRecipients
                .Where(token => !string.IsNullOrWhiteSpace(token))
                .Select(token => token.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList());
    }

    private string BuildInvestigatorAssignmentEmailHtml(Investigation investigation, string assignedInvestigatorLabel, string previousInvestigatorLabel)
    {
        return SMSEmailTemplateBuilder.BuildStandardEmail(
            title: "Investigation Assignment Updated",
            introHtml: $"An SMS Investigation {investigation.Code} has been assigned to {assignedInvestigatorLabel}",
            summaryFields:
            [
                new SMSEmailField { Label = "Report ID", Value = investigation.ReportCode ?? string.Empty },
                new SMSEmailField { Label = "Hazard ID", Value = investigation.HazardCode ?? string.Empty },
                new SMSEmailField { Label = "Investigation ID", Value = investigation.Code ?? string.Empty },
                new SMSEmailField { Label = "Assigned Investigator", Value = assignedInvestigatorLabel }
            ],
            sections:
            [
                new SMSEmailSection
                {
                    Title = "Assignment Context",
                    Fields =
                    [
                        new SMSEmailField { Label = "Previous Investigator", Value = previousInvestigatorLabel },
                        new SMSEmailField { Label = "Updated By", Value = _currentUserService?.UserCode ?? string.Empty },
                        new SMSEmailField { Label = "Updated On", Value = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
                        new SMSEmailField { Label = "Decision", Value = investigation.DecisionType ?? string.Empty }
                    ]
                }
            ],
            footerHtml: "This email was sent from SMS Notification Management");
    }

    #region Tab Handling
    private void OnTabSelect(int index)
    {
        selectedTabIndex = index;
        StateHasChanged();
    }
    #endregion

    /// <summary>
    /// Builds a detailed confirmation message for return to validation
    /// </summary>
    private string BuildReturnToValidationConfirmationMessage()
    {
        var hazardCount = 1; // Since this is tied to a single hazard
        var reportCode = InvestigationEntity?.ReportCode ?? "Unknown";
        
        var assignedInvestigatorName = ResolveInvestigatorDisplayName(InvestigationEntity?.AssignedInvestigatorId);

        var message = $"Are you sure you want to return investigation '{InvestigationEntity?.Code}' to the validation workflow?\n\n" +
                       $"Investigation Details:\n" +
                       $"Code: {InvestigationEntity.Code} Status: {InvestigationEntity.Status ?? "Unknown"}\n" +
                       $"Created: {InvestigationEntity.CreatedDate:yyyy-MM-dd}\n" +
                       $"Last Updated: {InvestigationEntity.UpdatedDate:yyyy-MM-dd}\n" +
                       $"Hazard Code: {InvestigationEntity?.HazardCode}\n" +
                       $"Report Code: {reportCode}\n" +
                       
                       $"Assigned To: {assignedInvestigatorName}\n\n";

       
        return message;
    }

    /// <summary>
    /// Handle the actual return to validation confirmation from custom modal
    /// </summary>
    private async Task HandleReturnToValidationConfirmation()
    {
        try
        {
            _showReturnToValidationModal = false;
            IsSaving = true;
            StateHasChanged();

            _logger.LogInformation("User confirmed return to validation for investigation {Code}", InvestigationEntity?.Code);

            // Perform the return to validation operation
            await HandleReturnToValidation();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error during return to validation for investigation {Code}", InvestigationEntity?.Code);
            await _notificationHelper.ShowErrorAsync($"An unexpected error occurred: {ex.Message}");
        }
        finally
        {
            IsSaving = false;
            StateHasChanged();
        }
    }

    /// <summary>
    /// Cancel the return to validation operation
    /// </summary>
    private void CancelReturnToValidationConfirmation()
    {
            _showReturnToValidationModal = false;
            _returnToValidationMessage = string.Empty;
        StateHasChanged();
        
        _logger.LogInformation("User cancelled return to validation for investigation {Code}", InvestigationEntity?.Code);
    }

    /// <summary>
    /// Gets the final warning message for display
    /// </summary>
    private string GetReturnToValidationFinalWarning()
    {
        return "THIS ACTION CANNOT BE UNDONE!";
    }

    private async Task PublishReportReturnedToValidationLiveUpdateAsync(string? reportCode, string sourceModule)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
        {
            return;
        }

        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = LiveUpdateEventNames.ReportReturnedToValidation,
            SourceModule = sourceModule,
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = $"Report returned to validation and ready for processing. ReportId={reportCode}",
            EntityType = nameof(Report),
            EntityCode = reportCode
        });
    }

    #region Decision Editing
    private async Task OnInterviewsChanged()
    {
        // Refresh the interviews count for the tab
        await LoadInterviews();
        StateHasChanged();
        
        // Log the interview status change for debugging
        _logger.LogInformation("Interview status changed for investigation {Code}. {CompletedCount} completed, {IncompleteCount} incomplete", 
            InvestigationEntity?.Code, GetCompletedInterviewsCount(), GetIncompleteInterviewsCount());
    }

    private async Task EditDecision()
    {
        if (InvestigationEntity is null) return;

        // Clear the decision date to allow editing
        InvestigationEntity.DecisionDate = null;
        StateHasChanged();

        await _notificationHelper.ShowSuccessAsync("Decision opened for editing. Make your changes and click 'Record Decision' to save.");
    }
    #endregion

    #region Validation Methods
    /// <summary>
    /// Validates that all interviews associated with this investigation are complete
    /// </summary>
    /// <returns>List of incomplete interviews</returns>
    private async Task<List<Interview>> ValidateInterviewsComplete()
    {
        try
        {
            // Reload interviews to get the most current status
            await LoadInterviews();

            // Filter interviews that are NOT in a completed state
            var incompleteInterviews = Interviews.Where(interview => 
                interview.Status != InterviewStatus.InterviewComplete &&
                interview.Status != InterviewStatus.UnableToConduct &&
                interview.Status != InterviewStatus.InterviewCanceled
            ).ToList();

            _logger.LogInformation("Investigation {Code}: Found {TotalInterviews} total interviews, {IncompleteCount} incomplete", 
                InvestigationEntity?.Code, Interviews.Count, incompleteInterviews.Count);

            if (incompleteInterviews.Any())
            {
                _logger.LogWarning("Investigation {Code} has incomplete interviews: {IncompleteInterviews}", 
                    InvestigationEntity?.Code, 
                    string.Join(", ", incompleteInterviews.Select(i => $"{i.Code}={i.Status.Name}")));
            }

            return incompleteInterviews;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error validating interview completeness for investigation {Code}", InvestigationEntity?.Code);
            await _notificationHelper.ShowErrorAsync("Error checking interview status. Please try again.");
            return new List<Interview>(); // Return empty list to allow operation but log the error
        }
    }
    #endregion

    #region UI Helper Methods
    /// <summary>
    /// Gets the count of incomplete interviews for UI display
    /// </summary>
    /// <returns>Number of incomplete interviews</returns>
    private int GetIncompleteInterviewsCount()
    {
        return Interviews.Count(interview => 
            interview.Status != InterviewStatus.InterviewComplete &&
            interview.Status != InterviewStatus.UnableToConduct &&
            interview.Status != InterviewStatus.InterviewCanceled);
    }

    /// <summary>
    /// Gets the count of completed interviews for UI display
    /// </summary>
    /// <returns>Number of completed interviews</returns>
    private int GetCompletedInterviewsCount()
    {
        return Interviews.Count(interview => 
            interview.Status == InterviewStatus.InterviewComplete ||
            interview.Status == InterviewStatus.UnableToConduct ||
            interview.Status == InterviewStatus.InterviewCanceled);
    }

    /// <summary>
    /// Determines if the investigation can be completed based on interview status
    /// </summary>
    /// <returns>True if all interviews are complete, false otherwise</returns>
    private bool CanCompleteInvestigation()
    {
        if (InvestigationEntity is null) return false;
        
        // Must have decision recorded
        if (!InvestigationEntity.HasDecision) return false;
        
        // All interviews must be in completed state
        return GetIncompleteInterviewsCount() == 0;
    }

    /// <summary>
    /// Gets a summary message about interview completion status
    /// </summary>
    /// <returns>Status message for display</returns>
    private string GetInterviewCompletionStatus()
    {
        var total = Interviews.Count;
        var completed = GetCompletedInterviewsCount();
        var incomplete = GetIncompleteInterviewsCount();

        if (total == 0)
            return "No interviews associated with this investigation";
        
        if (incomplete == 0)
            return $"All {total} interview(s) are completed";
        
        return $"{completed} of {total} interview(s) completed, {incomplete} still pending";
    }

    /// <summary>
    /// Gets the subtitle for the page header showing completion status
    /// </summary>
    /// <returns>Subtitle with completion status</returns>
    private string GetInvestigationSubtitle()
    {
        var baseSubtitle = "Conduct comprehensive investigations into safety incidents and hazard reports";
        
        if (InvestigationEntity is null) 
            return baseSubtitle;

        var total = Interviews.Count;
        if (total == 0) 
            return baseSubtitle;

        var incomplete = GetIncompleteInterviewsCount();
        if (incomplete > 0)
            return $"{baseSubtitle} • {incomplete} of {total} interview(s) still pending completion";
        
        return $"{baseSubtitle} • All {total} interview(s) completed - Ready to close";
    }

    /// <summary>
    /// Gets the file count text for the Evidence tab
    /// </summary>
    /// <returns>File count as string</returns>
    private string GetFileCountText()
    {
        return EvidenceFiles.Count.ToString();
    }

    private string ResolveInvestigatorDisplayName(string? investigatorCode)
    {
        if (string.IsNullOrWhiteSpace(investigatorCode))
        {
            return "Unassigned";
        }

        var investigator = AvailableInvestigators.FirstOrDefault(i =>
            string.Equals(i.Code, investigatorCode, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(investigator?.DisplayName))
        {
            return investigator.DisplayName;
        }

        return investigatorCode;
    }

    /// <summary>
    /// Navigate back to investigations listings
    /// </summary>
    private async Task NavigateToListings()
    {
        if (_isNavigatingAway)
        {
            return;
        }

        _isNavigatingAway = true;

        try
        {
            if (!string.IsNullOrWhiteSpace(_activeInvestigationLockKey))
            {
                try
                {
                    await ReleaseActiveInvestigationLockAsync("NavigateToListings");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to release investigation lock before navigation for {InvestigationId}", InvestigationId);
                }
            }

            var returnTarget = ReturnTo;
            var destination = "/SMSListings/Investigations";

            if (string.Equals(returnTarget, "report-processing", StringComparison.OrdinalIgnoreCase))
            {
                destination = "/SMSRiskManagement/ReportProcessing";
            }
            else if (string.Equals(returnTarget, "risk-registry", StringComparison.OrdinalIgnoreCase))
            {
                destination = "/SMSAssurance/RiskRegistry";
            }
            else if (string.Equals(returnTarget, "report-validation", StringComparison.OrdinalIgnoreCase)
                     && !string.IsNullOrWhiteSpace(InvestigationEntity?.ReportCode))
            {
                destination = $"/SMSRiskManagement/ReportValidation/{InvestigationEntity.ReportCode}";
            }

            _navigation.NavigateToSecure(destination);
        }
        finally
        {
            _isNavigatingAway = false;
        }
    }

    private bool IsInvestigationDirty()
    {
        var current = CaptureCurrentInvestigationState();
        if (current is null)
        {
            return false;
        }

        if (_originalInvestigationState is null)
        {
            return true;
        }

        return !_originalInvestigationState.Equals(current);
    }

    private InvestigationEditableState? CaptureCurrentInvestigationState()
    {
        if (InvestigationEntity is null)
        {
            return null;
        }

        return new InvestigationEditableState(
            InvestigationEntity.AssignedInvestigatorId,
            InvestigationStatusId,
            InvestigationEntity.DecisionType,
            InvestigationEntity.InvestigationObjectives,
            InvestigationEntity.InvestigationPlan,
            InvestigationEntity.InvestigationNotes);
    }

    private sealed record InvestigationEditableState(
        string? AssignedInvestigatorId,
        string? InvestigationStatusId,
        string? DecisionType,
        string? InvestigationObjectives,
        string? InvestigationPlan,
        string? InvestigationNotes);
    #endregion
}


