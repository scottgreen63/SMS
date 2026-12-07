
using SMS3.Components.Shared.UIHelpers;
using SMS3.Components.Shared;
using SMS3.Configuration.Extensions;
using SMS_Domain.Errors;
using SMS3.Hubs.Contracts;
using SMS_Domain.Events;
using SMS_Domain.ValueObjects;

namespace SMS3.Components.Pages.SMSRiskManagement;

/// <summary>
/// Code-behind for HazardMitigation creation/editing page
/// Handles comprehensive mitigation creation and update for SMS compliance
/// </summary>
public partial class HazardMitigation : ComponentBase, IDisposable
{
    #region Injected Services
    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private NavigationManager _navigation { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;
    [Inject] private IBaseEventBus _eventBus { get; set; } = default!;
    [Inject] private ILogger<HazardMitigation> _logger { get; set; } = default!;
    [Inject] private ILiveUpdatesPublisher _liveUpdatesPublisher { get; set; } = default!;
    [Inject] private IRecordLockLeaseCoordinator _recordLockLeaseCoordinator { get; set; } = default!;

    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;

    #endregion

    #region Parameters
    [Parameter] public string MitigationCode { get; set; } = default!;
    #endregion

    #region State Properties
    private bool IsLoading { get; set; } = true;
    private bool IsSaving { get; set; } = false;
    private bool _isEditMode => !string.IsNullOrWhiteSpace(MitigationCode);
    private bool _showHazardDescriptionModal = false;
    private string _selectedHazardDescription = string.Empty;
    private string _selectedHazardCode = string.Empty;

    // Use the Domain Entity directly - NO MODELS!
    public Mitigation CurrentMitigation { get; set; } = new(new MitigationID(Guid.NewGuid().ToString()));
    public Hazard? RelatedHazard { get; set; }

    private string DisplayHazardCode =>
        !string.IsNullOrWhiteSpace(CurrentMitigation?.HazardCode)
            ? CurrentMitigation.HazardCode
            : !string.IsNullOrWhiteSpace(RelatedHazard?.Code)
                ? RelatedHazard.Code
                : _selectedHazardCode;

    public string PageTitle => _isEditMode
        ? $"Edit Hazard Mitigation - {DisplayHazardCode} - {MitigationCode}"
        : "Create Hazard Mitigation";
    public string PageSubtitle => _isEditMode ? "Modify existing hazard mitigation information" : "Create new hazard mitigation strategy";
    #endregion

    #region Dropdown Options
    private readonly List<string> ControlTypes = new()
    {
        "Eliminate", "Engineering Control", "Administrative Control", "Personal Protective Equipment"
    };

    private List<MitigationStatus> StatusOptions => MitigationStatus.GetAllValues().ToList();


    // ? UPDATED: Replace hardcoded organization list with SMSOrganization enum
    private List<string> Organizations => SMSOrganization.GetAllOrganizations()
        .Select(o => o.Name)
        .OrderBy(name => name)
        .ToList();
    #endregion

    #region Lifecycle Methods
    protected override async Task OnInitializedAsync()
    {
        await LoadDataAsync();
    }

    public void Dispose()
    {
        _recordLockLeaseCoordinator.StopHeartbeat(BuildCurrentSessionKey());
        _ = InvokeAsync(() => ReleaseOwnedReportLockIfAnyAsync("NavigationAway"));
    }
    #endregion

    #region Data Loading
    private async Task LoadDataAsync()
    {
        try
        {
            IsLoading = true;

            if (_isEditMode)
            {
                // Edit mode: Load existing mitigation
                await LoadExistingMitigation();
            }
            else
            {
                // Create mode: Initialize new entity with defaults
                var mitigationId = new MitigationID(Guid.NewGuid().ToString());
                CurrentMitigation = new SMS_Domain.Entities.Mitigation(mitigationId)
                {
                    Status = MitigationStatus.PendingApproval,
                    Type = "Administrative Control",
                    Progress = 0,
                    TargetDate = DateTime.Now.AddMonths(3)
                };

                // ?? AUDIT: Set creation audit fields
                CurrentMitigation.CreatedBy = GetCurrentUserId();
                CurrentMitigation.CreatedDate = DateTime.Now;
            }

            _logger.LogInformation("Loaded hazard mitigation {Mode} page for Code: {Code} by user: {UserId}",
                _isEditMode ? "edit" : "creation", MitigationCode ?? "New", GetCurrentUserId());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading hazard mitigation page for Code: {Code}", MitigationCode);
            await _notificationHelper.ShowErrorAsync("Error loading hazard mitigation page");
        }
        finally
        {
            IsLoading = false;
            StateHasChanged();
        }
    }

    private async Task LoadExistingMitigation()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(MitigationCode))
                return;

            _logger.LogInformation("Loading existing hazard mitigation: {Code}", MitigationCode);

            var mitigationQuery = new GetMitigationByCodeQuery(new MitigationID(MitigationCode));
            var mitigationResult = await _mediator.SendAsync(mitigationQuery, CancellationToken.None);

            if (mitigationResult.IsSuccess && mitigationResult.Value is not null)
            {
                CurrentMitigation = mitigationResult.Value;
                _selectedHazardCode = CurrentMitigation.HazardCode ?? string.Empty;
                await LoadRelatedHazardAsync(CurrentMitigation.HazardCode);
                _logger.LogInformation("Successfully loaded existing hazard mitigation: {Code}", MitigationCode);
            }
            else
            {
                await _notificationHelper.ShowErrorAsync($"Hazard mitigation '{MitigationCode}' not found");
                _logger.LogError("Failed to load hazard mitigation {Code}: {Error}", MitigationCode, mitigationResult.Error?.Message);
                _navigation.NavigateToSecure("/SMSListings/Mitigations");
                return;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading existing hazard mitigation: {Code}", MitigationCode);
            await _notificationHelper.ShowErrorAsync("Error loading existing hazard mitigation");
            _navigation.NavigateToSecure("/SMSListings/Mitigations");
        }
    }

    private async Task LoadRelatedHazardAsync(string? hazardCode)
    {
        RelatedHazard = null;

        if (string.IsNullOrWhiteSpace(hazardCode))
        {
            return;
        }

        _selectedHazardCode = hazardCode;

        try
        {
            var hazardQuery = new GetHazardByCodeQuery(new HazardID(hazardCode));
            var hazardResult = await _mediator.SendAsync(hazardQuery, CancellationToken.None);

            if (hazardResult.IsSuccess)
            {
                RelatedHazard = hazardResult.Value;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to load related hazard {HazardCode} for mitigation {MitigationCode}", hazardCode, MitigationCode);
        }
    }
    #endregion

    #region Form Actions
    private async Task HandleFormSubmit(Mitigation mitigation)
    {
        await SaveMitigation();
    }

    private async Task SaveMitigation()
    {
        try
        {
            IsSaving = true;
            StateHasChanged();

            // Validate required fields
            if (!await ValidateForm())
            {
                return;
            }

            if (_isEditMode)
            {
                await UpdateExistingMitigation();
            }
            else
            {
                await CreateNewMitigation();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving hazard mitigation for Code: {Code}", MitigationCode);
            await _notificationHelper.ShowErrorAsync("Error saving hazard mitigation");
        }
        finally
        {
            IsSaving = false;
            StateHasChanged();
        }
    }

    private async Task CreateNewMitigation()
    {
        // Generate new code and update entity
        var mitigationCode = $"MIT-{DateTime.Now:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";
        CurrentMitigation.Code = mitigationCode;

        // ?? AUDIT: Set creation audit fields with current user
        CurrentMitigation.CreatedBy = GetCurrentUserId();
        CurrentMitigation.CreatedDate = DateTime.Now;

        // Save using CREATE command
        var createCommand = new CreateMitigationCommand(CurrentMitigation);
        var result = await _mediator.SendAsync(createCommand, CancellationToken.None);

        if (result.IsSuccess)
        {
            await _notificationHelper.ShowSuccessAsync($"Hazard mitigation {CurrentMitigation.Code} created successfully!");
            _logger.LogInformation("Created hazard mitigation: {Code} by user: {UserId}",
                CurrentMitigation.Code, GetCurrentUserId());
            await ReleaseOwnedReportLockIfAnyAsync("CreateCompleted");
            _navigation.NavigateToSecure("/SMSListings/Mitigations");
        }
        else
        {
            await _notificationHelper.ShowErrorAsync($"Failed to create hazard mitigation: {result.Error?.Message}");
            _logger.LogError("Failed to create hazard mitigation: {Error} by user: {UserId}",
                result.Error?.Message, GetCurrentUserId());
        }
    }

    private async Task UpdateExistingMitigation()
    {
        // ?? AUDIT: Set update audit fields with current user
        CurrentMitigation.UpdatedBy = GetCurrentUserId();
        CurrentMitigation.UpdatedDate = DateTime.Now;

        // Save using UPDATE command
        var updateCommand = new UpdateMitigationCommand(CurrentMitigation);
        var result = await _mediator.SendAsync(updateCommand, CancellationToken.None);

        if (result.IsSuccess)
        {
            await _notificationHelper.ShowSuccessAsync($"Hazard mitigation {CurrentMitigation.Code} updated successfully!");
            _logger.LogInformation("Updated hazard mitigation: {Code} by user: {UserId}",
                CurrentMitigation.Code, GetCurrentUserId());
            await ReleaseOwnedReportLockIfAnyAsync("UpdateCompleted");
            _navigation.NavigateToSecure("/SMSListings/Mitigations");
        }
        else
        {
            await _notificationHelper.ShowErrorAsync($"Failed to update hazard mitigation: {result.Error?.Message}");
            _logger.LogError("Failed to update hazard mitigation {Code}: {Error} by user: {UserId}",
                CurrentMitigation.Code, result.Error?.Message, GetCurrentUserId());
        }
    }

    private async Task CancelAndReturn()
    {
        await ReleaseOwnedReportLockIfAnyAsync("Cancel");
        _navigation.NavigateToSecure("/SMSListings/Mitigations");
    }
    #endregion

    #region Validation
    private async Task<bool> ValidateForm()
    {
        if (string.IsNullOrWhiteSpace(CurrentMitigation.Name))
        {
            await _notificationHelper.ShowErrorAsync("Hazard mitigation name is required");
            return false;
        }

        if (string.IsNullOrWhiteSpace(CurrentMitigation.Description))
        {
            await _notificationHelper.ShowErrorAsync("Description is required");
            return false;
        }

        if (string.IsNullOrWhiteSpace(CurrentMitigation.AssignedTo))
        {
            await _notificationHelper.ShowErrorAsync(DomainErrors.MitigationError.AssignedToRequired.Message);
            return false;
        }

        var assigneeEmailResult = Email.Create(CurrentMitigation.AssignedTo);
        if (assigneeEmailResult.IsFailure)
        {
            await _notificationHelper.ShowErrorAsync(DomainErrors.MitigationError.AssignedToInvalidEmail.Message);
            return false;
        }

        CurrentMitigation.AssignedTo = assigneeEmailResult.Value.Value;

        return true;
    }
    #endregion

    #region Helper Methods
    // Get the appropriate button text based on mode
    public string GetSaveButtonText()
    {
        return _isEditMode ? "Update Hazard Mitigation" : "Create Hazard Mitigation";
    }

    // Get the appropriate button icon based on mode
    public string GetSaveButtonIcon()
    {
        return _isEditMode ? "save" : "add";
    }

    private void ShowHazardDescriptionDialog()
    {
        _selectedHazardCode = string.IsNullOrWhiteSpace(CurrentMitigation.HazardCode)
            ? "Unknown"
            : CurrentMitigation.HazardCode;

        _selectedHazardDescription = string.IsNullOrWhiteSpace(RelatedHazard?.Description)
            ? "No hazard description available."
            : RelatedHazard.Description;

        _showHazardDescriptionModal = true;
    }

    private void CloseHazardDescriptionModal()
    {
        _showHazardDescriptionModal = false;
        _selectedHazardDescription = string.Empty;
        _selectedHazardCode = string.Empty;
    }
    #endregion

    #region Authentication Helpers
    /// <summary>
    /// Get the current authenticated user ID for audit fields
    /// Returns actual user ID instead of "SYSTEM" hardcoding
    /// </summary>
    protected string GetCurrentUserId()
    {
        return _currentUserService.UserCode;
    }

    private string BuildCurrentSessionKey()
    {
        return $"hazard-mitigation:{_currentUserService?.UserCode}:{GetHashCode()}";
    }

    private static string? ResolveReportCodeForLock(Mitigation? mitigation, Hazard? hazard)
    {
        if (!string.IsNullOrWhiteSpace(mitigation?.ReportCode))
        {
            return mitigation.ReportCode;
        }

        if (!string.IsNullOrWhiteSpace(hazard?.ReportCode))
        {
            return hazard.ReportCode;
        }

        return null;
    }

    private async Task ReleaseOwnedReportLockIfAnyAsync(string action)
    {
        var reportCode = ResolveReportCodeForLock(CurrentMitigation, RelatedHazard);
        if (string.IsNullOrWhiteSpace(reportCode))
        {
            return;
        }

        var lockKey = LiveUpdateRecordLock.BuildKey(reportCode);
        var activeLock = RecordLockStateStore.GetActiveLocks()
            .FirstOrDefault(lockInfo => string.Equals(lockInfo.LockKey, lockKey, StringComparison.OrdinalIgnoreCase));

        if (activeLock is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(activeLock.LockedByUserCode)
            && !string.Equals(activeLock.LockedByUserCode, _currentUserService?.UserCode, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await _recordLockLeaseCoordinator.OnLockReleasedAsync(
            BuildCurrentSessionKey(),
            lockKey,
            _currentUserService?.UserCode,
            PublishReportLockAsync,
            action);
    }

    private async Task PublishReportLockAsync(string lockKey, bool isLocked, string action)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = nameof(HazardMitigation),
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action, _currentUserService?.UserCode),
            EntityType = nameof(Mitigation),
            EntityCode = lockKey
        });
    }

    
    #endregion
}
