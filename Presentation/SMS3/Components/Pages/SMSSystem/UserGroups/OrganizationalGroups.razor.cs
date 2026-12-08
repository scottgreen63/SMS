using SMS_Application.Interfaces;
using SMS_Domain.Events;
using SMS_Shared.Configuration;

using SMS3.Components.Shared.UIHelpers;
using SMS3.Components.Shared;
using SMS3.Configuration.Extensions;
using SMS3.Hubs.Contracts;
using SMS_Domain.Enums;
using System.ComponentModel.DataAnnotations;
using System.Net.Mail;

namespace SMS3.Components.Pages.SMSSystem.UserGroups;

// Simple dropdown option class for UI binding
public class DropdownOption
{
    public string Value { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    public DropdownOption() { }

    public DropdownOption(string value, string text)
    {
        Value = value;
        Text = text;
    }
}

public partial class OrganizationalGroups : ComponentBase, IEventReceiver, IDisposable
{
    #region Dependency Injection

    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private ILogger<OrganizationalGroups> _logger { get; set; } = default!;
    [Inject] private NavigationManager _navigation { get; set; } = default!;
    [Inject] private IBaseEventBus _eventBus { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;
    [Inject] private DialogService _dialogService { get; set; } = default!;

    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;
    [Inject] private ILiveUpdatesPublisher _liveUpdatesPublisher { get; set; } = default!;

    #endregion

    private static bool IsEmailFormat(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        try
        {
            var address = new MailAddress(email.Trim());
            return string.Equals(address.Address, email.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    #region Parameters

    [Parameter] public string? GroupCode { get; set; }

    #endregion

    #region Properties

    private List<SMSOrganizationalGroup> SMSOrganizationalGroups { get; set; } = new();
    private bool _showInactiveGroups { get; set; }
    private IEnumerable<SMSOrganizationalGroup> FilteredOrganizationalGroups =>
        _showInactiveGroups
            ? SMSOrganizationalGroups
            : SMSOrganizationalGroups.Where(group => group.IsActive);
    private int InactiveGroupCount => SMSOrganizationalGroups.Count(group => !group.IsActive);
    private List<SMSOrganizationalUser> SMSOrganizationalUsers { get; set; } = new();
    private List<SMSCompany> CompanyOptions { get; set; } = new();
    private Dictionary<string, int> GroupMemberCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    private List<SMSOrganizationalUser> GroupMembers { get; set; } = new();
    private List<SMSOrganizationalUser> AvailableUsers { get; set; } = new();
    private SMSOrganizationalGroup? _currentGroup { get; set; }
    private bool _isEditMode { get; set; }
    private bool _isManagingMembers { get; set; }
    private string? _currentGroupCode { get; set; }

    // Grid reference
    private RadzenDataGrid<SMSOrganizationalGroup>? _groupsGrid;

    // Selection tracking for member management
    private Dictionary<string, bool> SelectedUsers { get; set; } = new();

    private string _successMessage { get; set; } = string.Empty;
    private string _errorMessage { get; set; } = string.Empty;
    private bool _isSaving { get; set; } = false;
    private readonly HashSet<string> _lockedRecordKeys = new(StringComparer.OrdinalIgnoreCase);
    private string _activeEditLockKey = string.Empty;

    #endregion

    #region Modal Properties

    private bool _showCreateModal { get; set; } = false;
    private bool _showEditModal { get; set; } = false;
    private bool _showMembersModal { get; set; } = false;
    private bool _showDeleteModal { get; set; } = false;
    private string _newGroupName { get; set; } = string.Empty;
    private string _newDescription { get; set; } = string.Empty;
    private string _newContactEmail { get; set; } = string.Empty;
    private string _newGroupType { get; set; } = string.Empty;
    private string _newAuthorityLevel { get; set; } = string.Empty;
    private HashSet<string> _newAllowedCompanyCodes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    private string _editGroupName { get; set; } = string.Empty;
    private string _editDescription { get; set; } = string.Empty;
    private string _editContactEmail { get; set; } = string.Empty;
    private string _editGroupType { get; set; } = string.Empty;
    private string _editAuthorityLevel { get; set; } = string.Empty;
    private HashSet<string> _editAllowedCompanyCodes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    private bool _editIsActive { get; set; } = true;
    private string _deleteGroupCode { get; set; } = string.Empty;
    private string _deleteGroupName { get; set; } = string.Empty;

    private bool _createValidationActive = false;
    private bool _editValidationActive = false;
    private bool _isCreateGroupNameValid = true;
    private bool _isCreateGroupTypeValid = true;
    private bool _isCreateContactEmailValid = true;
    private bool _isCreateAuthorityLevelValid = true;
    private bool _isEditGroupNameValid = true;
    private bool _isEditGroupTypeValid = true;
    private bool _isEditContactEmailValid = true;
    private bool _isEditAuthorityLevelValid = true;

    #endregion

    #region Dropdown Options

    private List<DropdownOption> GroupTypeOptions { get; set; } = new();
    private List<DropdownOption> AuthorityLevelOptions { get; set; } = new();

    private readonly List<StatusOption> StatusOptions = new()
    {
        new() { Text = "Active", Value = true },
        new() { Text = "Inactive", Value = false }
    };

    

    #endregion

    #region Lifecycle Methods

    protected override async Task OnInitializedAsync()
    {
        EventBusDispatcher.Register(this, _currentUserService?.UserCode ?? string.Empty, BuildCurrentSessionKey());
        InitializeDropdownOptions();
        await LoadDataAsync();
    }

    public void Dispose()
    {
        EventBusDispatcher.Unregister(this);
    }

    public async Task HandleEventAsync(NotificationSeverity severity, string title, string message, int duration)
    {
        if (!title.Contains(LiveUpdateEventNames.RecordEditLocked, StringComparison.OrdinalIgnoreCase)
            && !title.Contains(LiveUpdateEventNames.RecordEditReleased, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var lockKey = LiveUpdateRecordLockMessage.TryExtractLockKey(message);
        if (string.IsNullOrWhiteSpace(lockKey)
            || !lockKey.StartsWith("OrganizationalGroup:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await InvokeAsync(async () =>
        {
            if (title.Contains(LiveUpdateEventNames.RecordEditLocked, StringComparison.OrdinalIgnoreCase))
            {
                _lockedRecordKeys.Add(lockKey);
            }
            else
            {
                _lockedRecordKeys.Remove(lockKey);
                await LoadDataAsync();
                if (_groupsGrid is not null)
                {
                    await _groupsGrid.Reload();
                }
            }

            StateHasChanged();
        });
    }

    protected override async Task OnParametersSetAsync()
    {
        // No longer need route parameter handling since we use modals
        await Task.CompletedTask;
    }

    #endregion

    #region Data Loading

    private async Task LoadDataAsync()
    {
        try
        {
            // Load Organizational Groups
            var groupsQuery = new GetAllSMSOrganizationalGroupsQuery();
            var groupsResult = await _mediator.SendAsync(groupsQuery, CancellationToken.None);
            SMSOrganizationalGroups = groupsResult.IsSuccess ?
                groupsResult.Value?.ToList() ?? new List<SMSOrganizationalGroup>() :
                new List<SMSOrganizationalGroup>();

            // Load Organizational Users for potential group assignments
            var usersQuery = new GetAllSMSOrganizationalUsersQuery();
            var usersResult = await _mediator.SendAsync(usersQuery, CancellationToken.None);
            SMSOrganizationalUsers = usersResult.IsSuccess ?
                usersResult.Value?.Where(u => u.IsActive).ToList() ?? new List<SMSOrganizationalUser>() :
                new List<SMSOrganizationalUser>();

            CompanyOptions = SMSCompany.GetAllValuesList()
                .Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Value))
                .OrderBy(c => c.Company)
                .ToList();

            await LoadGroupMemberCountsAsync();

            _logger.LogInformation("Loaded {GroupCount} organizational groups and {UserCount} organizational users",
                SMSOrganizationalGroups.Count, SMSOrganizationalUsers.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading data");
            await ShowErrorAsyncNotification("Error loading data. Please try again.");
        }
    }

    #endregion

    private async Task LoadGroupMemberCountsAsync()
    {
        GroupMemberCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in SMSOrganizationalGroups)
        {
            if (string.IsNullOrWhiteSpace(group.Code))
            {
                continue;
            }

            var groupMembersQuery = new GetUsersByOrganizationalGroupCodeQuery(group.Code);
            var membersResult = await _mediator.SendAsync(groupMembersQuery, CancellationToken.None);
            GroupMemberCounts[group.Code] = membersResult.IsSuccess
                ? membersResult.Value?.Count() ?? 0
                : 0;
        }
    }

    private int GetAssignedUsersCount(string? groupCode)
    {
        if (string.IsNullOrWhiteSpace(groupCode))
        {
            return 0;
        }

        return GroupMemberCounts.TryGetValue(groupCode, out var count) ? count : 0;
    }

    private static int GetAllowedCompaniesCount(SMSOrganizationalGroup? group)
    {
        return group?.AllowedCompanyCodes?.Count(c => !string.IsNullOrWhiteSpace(c)) ?? 0;
    }

    private async Task ShowAllowedCompanies(SMSOrganizationalGroup group)
    {
        var allowedCodes = group.AllowedCompanyCodes?
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? new List<string>();

        if (!allowedCodes.Any())
        {
            await _dialogService.Alert(
                "No specific allowed companies configured. All companies are currently allowed.",
                $"Allowed Companies - {group.Name}",
                new AlertOptions { OkButtonText = "Close" });
            return;
        }

        var allowedCompanies = CompanyOptions
            .Where(c => allowedCodes.Contains(c.Value, StringComparer.OrdinalIgnoreCase))
            .Select(c => new AllowedCompanyDisplayItem { Code = c.Value, Name = c.Company })
            .OrderBy(c => c.Name)
            .ToList();

        await _dialogService.OpenAsync<AllowedCompaniesDialog>($"Allowed Companies - {group.Name}",
            new Dictionary<string, object?>
            {
                { "AllowedCompanies", allowedCompanies }
            },
            new DialogOptions { Width = "600px", Height = "480px", Resizable = true, Draggable = true });
    }

    private bool IsGroupDeleteDisabled(string? groupCode)
    {
        return GetAssignedUsersCount(groupCode) > 0;
    }

    private string GetDeleteTooltip(string? groupCode)
    {
        var assignedCount = GetAssignedUsersCount(groupCode);
        return assignedCount > 0
            ? $"Cannot delete. {assignedCount} user(s) assigned."
            : "Delete Group";
    }

    #region Edit Operations

    private async Task EditGroup(string groupCode)
    {
        if (string.IsNullOrWhiteSpace(groupCode))
        {
            await ShowErrorAsyncNotification("Group code is required.");
            return;
        }

        var lockKey = BuildRecordLockKey(groupCode);
        if (!await TryAcquireRecordLockAsync(lockKey, "EditStart").ConfigureAwait(false))
        {
            await ShowInfoAsyncNotification("This group is currently being edited by another session.").ConfigureAwait(false);
            return;
        }

        try
        {
            var getGroupQuery = new GetSMSOrganizationalGroupByCodeQuery(groupCode);
            var groupResult = await _mediator.SendAsync(getGroupQuery, CancellationToken.None);

            if (groupResult.IsFailure)
            {
                await ShowErrorAsyncNotification("Group not found.");
                return;
            }

            _currentGroup = groupResult.Value;

            // Set edit form values
            _editGroupName = _currentGroup.Name ?? string.Empty;
            _editDescription = _currentGroup.Description ?? string.Empty;
            _editContactEmail = _currentGroup.ContactEmail ?? string.Empty;
            _editGroupType = _currentGroup.GroupType.ToUpper() ?? string.Empty;
            _editAuthorityLevel = _currentGroup.AuthorityLevel ?? string.Empty;
            _editAllowedCompanyCodes = new HashSet<string>(
                _currentGroup.AllowedCompanyCodes ?? new List<string>(),
                StringComparer.OrdinalIgnoreCase);
            _editIsActive = _currentGroup.IsActive;

            // Debug logging to help identify binding issues
            _logger.LogInformation("Edit Modal - GroupType: {GroupType}, AuthorityLevel: {AuthorityLevel}", 
                _editGroupType, _editAuthorityLevel);

            // Open edit modal
            _showEditModal = true;
            StateHasChanged(); // Force UI refresh
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("EditOpenFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error loading group for edit: {GroupCode}", groupCode);
            await ShowErrorAsyncNotification("Error loading group. Please try again.");
        }
    }

    private async Task CancelEdit()
    {
        await ReleaseActiveRecordLockAsync("EditCanceled");
        _isEditMode = false;
        _currentGroup = null;
        _editGroupName = string.Empty;
        _editDescription = string.Empty;
        _editContactEmail = string.Empty;
        _editGroupType = string.Empty;
        _editAuthorityLevel = string.Empty;
        _editAllowedCompanyCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _editIsActive = true;
        _navigation.NavigateToSecure("/System/UserGroups/OrganizationalGroups");
    }

    private async Task CloseEditModal()
    {
        await ReleaseActiveRecordLockAsync("EditClosed");
        _showEditModal = false;
        _currentGroup = null;
        _editGroupName = string.Empty;
        _editDescription = string.Empty;
        _editContactEmail = string.Empty;
        _editGroupType = string.Empty; // This will select the default "-- Select --" option
        _editAuthorityLevel = string.Empty; // This will select the default "-- Select --" option
        _editAllowedCompanyCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _editIsActive = true;
        ResetEditValidationState();
    }

    #endregion

    #region CRUD Operations

    private async Task CreateGroup()
    {
        _createValidationActive = true;

        if (!ValidateCreateForm(out var validationErrors))
        {
            await ShowValidationErrorsAsync(validationErrors);
            return;
        }

        try
        {
            _isSaving = true;
            StateHasChanged();

            // Create group entity
            var groupCode = $"OG-{DateTime.Now:yyyyMMdd}-{Guid.NewGuid().ToString()[..8].ToUpper()}";
            var groupId = new SMSOrganizationalGroupID(groupCode);
            var group = new SMSOrganizationalGroup(groupId)
            {
                Code = groupCode,
                Name = _newGroupName,
                Description = _newDescription,
                ContactEmail = string.IsNullOrWhiteSpace(_newContactEmail) ? null : _newContactEmail.Trim(),
                GroupType = _newGroupType,
                AuthorityLevel = _newAuthorityLevel,
                IsActive = true,
                AllowedCompanyCodes = _newAllowedCompanyCodes.ToList()
            };

            var command = new CreateSMSOrganizationalGroupCommand(group);
            var result = await _mediator.SendAsync(command, CancellationToken.None);

            if (result.IsSuccess)
            {
                await ShowSuccessAsyncNotification($"Organizational group '{_newGroupName}' created successfully.");
                CloseCreateModal();
                await LoadDataAsync();
                await RefreshMembersAfterCompanyAssignmentSaveAsync(result.Value?.Code);
                if (_groupsGrid != null)
                    await _groupsGrid.Reload();
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to create organizational group.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating organizational group");
            await ShowErrorAsyncNotification("Error creating organizational group. Please try again.");
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    private async Task UpdateGroup()
    {
        if (_currentGroup is null)
        {
            await ShowErrorAsyncNotification("Group name is required.");
            return;
        }

        _editValidationActive = true;

        if (!ValidateEditForm(out var validationErrors))
        {
            await ShowValidationErrorsAsync(validationErrors);
            return;
        }

        try
        {
            _isSaving = true;
            StateHasChanged();

            // Update group properties
            _currentGroup.Name = _editGroupName;
            _currentGroup.Description = _editDescription;
            _currentGroup.ContactEmail = string.IsNullOrWhiteSpace(_editContactEmail) ? null : _editContactEmail.Trim();
            _currentGroup.GroupType = _editGroupType;
            _currentGroup.AuthorityLevel = _editAuthorityLevel;
            _currentGroup.AllowedCompanyCodes = _editAllowedCompanyCodes.ToList();
            _currentGroup.IsActive = _editIsActive;

            var updateCommand = new UpdateSMSOrganizationalGroupCommand(_currentGroup);
            var result = await _mediator.SendAsync(updateCommand, CancellationToken.None);

            if (result.IsSuccess)
            {
                await ShowSuccessAsyncNotification($"Organizational group '{_editGroupName}' updated successfully.");
                var updatedGroupCode = _currentGroup.Code;
                await CloseEditModal();
                await LoadDataAsync();
                await RefreshMembersAfterCompanyAssignmentSaveAsync(updatedGroupCode);
                if (_groupsGrid != null)
                    await _groupsGrid.Reload();
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to update organizational group.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating organizational group: {GroupCode}", _currentGroup.Code);
            await ShowErrorAsyncNotification("Error updating organizational group. Please try again.");
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    private async Task DeleteGroup()
    {
        if (string.IsNullOrWhiteSpace(_deleteGroupCode))
        {
            await ShowErrorAsyncNotification("Group code is required for deletion.");
            return;
        }

        if (IsGroupDeleteDisabled(_deleteGroupCode))
        {
            await ShowErrorAsyncNotification($"Group '{_deleteGroupName}' cannot be deleted while users are assigned.");
            return;
        }

        try
        {
            _isSaving = true;
            StateHasChanged();

            // Get existing group to pass to delete command
            var getGroupQuery = new GetSMSOrganizationalGroupByCodeQuery(_deleteGroupCode);
            var groupResult = await _mediator.SendAsync(getGroupQuery, CancellationToken.None);

            if (groupResult.IsFailure)
            {
                await ShowErrorAsyncNotification("Group not found.");
                return;
            }

            var deleteCommand = new DeleteSMSOrganizationalGroupCommand(groupResult.Value);
            var result = await _mediator.SendAsync(deleteCommand, CancellationToken.None);

            if (result.IsSuccess)
            {
                await ShowSuccessAsyncNotification("Organizational group deleted successfully.");
                CloseDeleteModal();
                await LoadDataAsync();
                if (_groupsGrid != null)
                    await _groupsGrid.Reload();

                // If we're editing the deleted group, cancel edit mode
                if (_currentGroup?.Code == _deleteGroupCode)
                {
                    await CancelEdit();
                }
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to delete organizational group.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting organizational group: {GroupCode}", _deleteGroupCode);
            await ShowErrorAsyncNotification("Error deleting organizational group. Please try again.");
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    #endregion

    #region Modal Operations

    private void OpenCreateModal()
    {
        _newGroupName = string.Empty;
        _newDescription = string.Empty;
        _newContactEmail = string.Empty;
        _newGroupType = string.Empty;
        _newAuthorityLevel = string.Empty;
        _newAllowedCompanyCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ResetCreateValidationState();
        _showCreateModal = true;
    }

    private void CloseCreateModal()
    {
        _showCreateModal = false;
        _newGroupName = string.Empty;
        _newDescription = string.Empty;
        _newContactEmail = string.Empty;
        _newGroupType = string.Empty;
        _newAuthorityLevel = string.Empty;
        _newAllowedCompanyCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ResetCreateValidationState();
    }

    private bool ValidateCreateForm(out List<string> validationErrors)
    {
        validationErrors = new List<string>();

        _isCreateGroupNameValid = !string.IsNullOrWhiteSpace(_newGroupName);
        if (!_isCreateGroupNameValid)
        {
            validationErrors.Add("Group name is required.");
        }

        _isCreateGroupTypeValid = !string.IsNullOrWhiteSpace(_newGroupType);
        if (!_isCreateGroupTypeValid)
        {
            validationErrors.Add("Group type is required.");
        }

        _isCreateContactEmailValid = !string.IsNullOrWhiteSpace(_newContactEmail) && IsValidOptionalEmail(_newContactEmail);
        if (!_isCreateContactEmailValid)
        {
            validationErrors.Add(string.IsNullOrWhiteSpace(_newContactEmail)
                ? "Contact Email is required."
                : "Contact Email must be a valid email address.");
        }

        _isCreateAuthorityLevelValid = !string.IsNullOrWhiteSpace(_newAuthorityLevel);
        if (!_isCreateAuthorityLevelValid)
        {
            validationErrors.Add("Authority level is required.");
        }

        return validationErrors.Count == 0;
    }

    private bool ValidateEditForm(out List<string> validationErrors)
    {
        validationErrors = new List<string>();

        _isEditGroupNameValid = !string.IsNullOrWhiteSpace(_editGroupName);
        if (!_isEditGroupNameValid)
        {
            validationErrors.Add("Group name is required.");
        }

        _isEditGroupTypeValid = !string.IsNullOrWhiteSpace(_editGroupType);
        if (!_isEditGroupTypeValid)
        {
            validationErrors.Add("Group type is required.");
        }

        _isEditContactEmailValid = !string.IsNullOrWhiteSpace(_editContactEmail) && IsValidOptionalEmail(_editContactEmail);
        if (!_isEditContactEmailValid)
        {
            validationErrors.Add(string.IsNullOrWhiteSpace(_editContactEmail)
                ? "Contact Email is required."
                : "Contact Email must be a valid email address.");
        }

        _isEditAuthorityLevelValid = !string.IsNullOrWhiteSpace(_editAuthorityLevel);
        if (!_isEditAuthorityLevelValid)
        {
            validationErrors.Add("Authority level is required.");
        }

        return validationErrors.Count == 0;
    }

    private string GetCreateFieldValidationClass(bool isValid)
    {
        return _createValidationActive && !isValid ? "validation-error-field" : string.Empty;
    }

    private string GetCreateInputValidationClass(bool isValid)
    {
        return _createValidationActive && !isValid ? "default-validation-textbox" : string.Empty;
    }

    private string GetCreateDropdownValidationClass(bool isValid)
    {
        return _createValidationActive && !isValid ? "default-validation-dropdown" : string.Empty;
    }

    private string GetEditFieldValidationClass(bool isValid)
    {
        return _editValidationActive && !isValid ? "validation-error-field" : string.Empty;
    }

    private string GetEditInputValidationClass(bool isValid)
    {
        return _editValidationActive && !isValid ? "default-validation-textbox" : string.Empty;
    }

    private string GetEditDropdownValidationClass(bool isValid)
    {
        return _editValidationActive && !isValid ? "default-validation-dropdown" : string.Empty;
    }

    private void ResetCreateValidationState()
    {
        _createValidationActive = false;
        _isCreateGroupNameValid = true;
        _isCreateGroupTypeValid = true;
        _isCreateContactEmailValid = true;
        _isCreateAuthorityLevelValid = true;
    }

    private void ResetEditValidationState()
    {
        _editValidationActive = false;
        _isEditGroupNameValid = true;
        _isEditGroupTypeValid = true;
        _isEditContactEmailValid = true;
        _isEditAuthorityLevelValid = true;
    }

    private async Task ConfirmDelete(string groupCode, string groupName)
    {
        if (IsGroupDeleteDisabled(groupCode))
        {
            await ShowErrorAsyncNotification($"Group '{groupName}' cannot be deleted while users are assigned.");
            return;
        }

        _deleteGroupCode = groupCode;
        _deleteGroupName = groupName;
        _showDeleteModal = true;
    }

    private void CloseDeleteModal()
    {
        _showDeleteModal = false;
        _deleteGroupCode = string.Empty;
        _deleteGroupName = string.Empty;
    }

    private bool IsCreateCompanySelected(string companyCode) =>
        _newAllowedCompanyCodes.Contains(companyCode);

    private bool IsEditCompanySelected(string companyCode) =>
        _editAllowedCompanyCodes.Contains(companyCode);

    private void SetCreateCompanySelection(string companyCode, bool isSelected)
    {
        if (isSelected)
        {
            _newAllowedCompanyCodes.Add(companyCode);
            return;
        }

        _newAllowedCompanyCodes.Remove(companyCode);
    }

    private void SetEditCompanySelection(string companyCode, bool isSelected)
    {
        if (isSelected)
        {
            _editAllowedCompanyCodes.Add(companyCode);
            return;
        }

        _editAllowedCompanyCodes.Remove(companyCode);
    }

    private async Task RefreshMembersAfterCompanyAssignmentSaveAsync(string? groupCode)
    {
        if (string.IsNullOrWhiteSpace(groupCode)
            || !_showMembersModal
            || string.IsNullOrWhiteSpace(_currentGroupCode)
            || !string.Equals(_currentGroupCode, groupCode, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentGroup = SMSOrganizationalGroups.FirstOrDefault(g =>
            string.Equals(g.Code, groupCode, StringComparison.OrdinalIgnoreCase));

        if (_currentGroup is not null)
        {
            await LoadGroupMembersAsync(groupCode);
            StateHasChanged();
        }
    }

    #endregion

    #region Notification Methods (EventBus-Driven)

    private static bool IsValidOptionalEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return true;
        }

        return new EmailAddressAttribute().IsValid(email.Trim());
    }

    private async Task ShowErrorAsyncNotification(string message)
    {
        await _notificationHelper.ShowErrorAsync(message);
    }

    private async Task ShowValidationErrorsAsync(IEnumerable<string> errors)
    {
        var message = errors.FirstOrDefault(error => !string.IsNullOrWhiteSpace(error))?.Trim()
            ?? "Please correct validation errors and try again.";
        await ShowErrorAsyncNotification(message);
    }

    private async Task ShowSuccessAsyncNotification(string message)
    {
        await _notificationHelper.ShowSuccessAsync(message);
    }

    private async Task ShowInfoAsyncNotification(string message)
    {
        await _notificationHelper.ShowInfoAsync(message);
    }

    private static string BuildRecordLockKey(string groupCode)
    {
        return $"OrganizationalGroup:{groupCode?.Trim()}";
    }

    private bool IsActionLocked(string? groupCode)
    {
        if (string.IsNullOrWhiteSpace(groupCode))
        {
            return false;
        }

        return _lockedRecordKeys.Contains(BuildRecordLockKey(groupCode));
    }

    private async Task<bool> TryAcquireRecordLockAsync(string lockKey, string action)
    {
        if (_lockedRecordKeys.Contains(lockKey))
        {
            return false;
        }

        _activeEditLockKey = lockKey;
        await PublishRecordLockAsync(lockKey, true, action);
        _lockedRecordKeys.Add(lockKey);
        return true;
    }

    private async Task ReleaseActiveRecordLockAsync(string action)
    {
        var lockKey = _activeEditLockKey;
        if (string.IsNullOrWhiteSpace(lockKey))
        {
            var fallbackGroupCode = _currentGroup?.Code ?? _currentGroupCode;
            if (string.IsNullOrWhiteSpace(fallbackGroupCode))
            {
                return;
            }

            lockKey = BuildRecordLockKey(fallbackGroupCode);
        }

        _activeEditLockKey = string.Empty;
        await PublishRecordLockAsync(lockKey, false, action);
        _lockedRecordKeys.Remove(lockKey);
    }

    private async Task PublishRecordLockAsync(string lockKey, bool isLocked, string action)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = nameof(OrganizationalGroups),
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action),
            EntityType = nameof(SMSOrganizationalGroup),
            EntityCode = lockKey
        });
    }

    private string BuildCurrentSessionKey()
    {
        return $"organizational-groups:{_currentUserService?.UserCode}:{GetHashCode()}";
    }

    #endregion

    #region Member Management Operations

    private async Task ManageMembers(string groupCode)
    {
        if (string.IsNullOrWhiteSpace(groupCode))
        {
            await ShowErrorAsyncNotification("Group code is required to manage members.");
            return;
        }

        try
        {
            _currentGroupCode = groupCode;
            _isManagingMembers = true;

            // Find the current group
            _currentGroup = SMSOrganizationalGroups.FirstOrDefault(g => g.Code == groupCode);

            await LoadGroupMembersAsync(groupCode);

            // Show modal instead of navigating
            _showMembersModal = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error entering manage members mode for group: {GroupCode}", groupCode);
            await ShowErrorAsyncNotification("Error entering manage members mode. Please try again.");
        }
    }

    private async Task LoadGroupMembersAsync(string groupCode)
    {
        try
        {
            // Get users in this group
            var groupMembersQuery = new GetUsersByOrganizationalGroupCodeQuery(groupCode);
            var membersResult = await _mediator.SendAsync(groupMembersQuery, CancellationToken.None);
            GroupMembers = membersResult.IsSuccess ?
                membersResult.Value?.ToList() ?? new List<SMSOrganizationalUser>() :
                new List<SMSOrganizationalUser>();

            // Load available users (users not in this group)
            if (!SMSOrganizationalUsers.Any())
            {
                await LoadDataAsync();
            }

            var memberCodes = GroupMembers.Select(m => m.Code).ToHashSet();
            var groupAuthorityLevel = _currentGroup?.EffectiveAuthorityLevel ?? 0;
            var allowedCompanies = (_currentGroup?.AllowedCompanyCodes ?? new List<string>())
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            AvailableUsers = SMSOrganizationalUsers
                .Where(u => !memberCodes.Contains(u.Code))
                .Where(u => u.IsActive)
                .Where(u => u.EffectiveAuthorityLevel >= groupAuthorityLevel)
                .Where(u => allowedCompanies.Count == 0 || IsUserInAllowedCompany(u.Company, allowedCompanies))
                .ToList();

            // Initialize selection tracking
            SelectedUsers.Clear();
            foreach (var user in AvailableUsers)
            {
                SelectedUsers[user.Code] = false;
            }

            _logger.LogInformation("Loaded {MemberCount} group members and {AvailableCount} eligible users for group {GroupCode} at authority {GroupAuthorityLevel}",
                GroupMembers.Count, AvailableUsers.Count, groupCode, groupAuthorityLevel);

            GroupMemberCounts[groupCode] = GroupMembers.Count;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading group members for group: {GroupCode}", groupCode);

            // For now, if the query fails, just load empty collections
            GroupMembers = new List<SMSOrganizationalUser>();
            var groupAuthorityLevel = _currentGroup?.EffectiveAuthorityLevel ?? 0;
            var allowedCompanies = (_currentGroup?.AllowedCompanyCodes ?? new List<string>())
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            AvailableUsers = SMSOrganizationalUsers?
                .Where(u => u.IsActive)
                .Where(u => u.EffectiveAuthorityLevel >= groupAuthorityLevel)
                .Where(u => allowedCompanies.Count == 0 || IsUserInAllowedCompany(u.Company, allowedCompanies))
                .ToList() ?? new List<SMSOrganizationalUser>();
            GroupMemberCounts[groupCode] = 0;
        }
    }

    private async Task ExitMemberManagement()
    {
        // Reset member management state
        _isManagingMembers = false;
        _currentGroupCode = null;
        _currentGroup = null;

        _logger.LogInformation("Exited member management view");
        await ShowInfoAsyncNotification("Returned to group management");

        _navigation.NavigateToSecure("/System/UserGroups/OrganizationalGroups");
    }

    private void CloseMembersModal()
    {
        _showMembersModal = false;
        _isManagingMembers = false;
        _currentGroupCode = null;
        _currentGroup = null;
        GroupMembers.Clear();
        AvailableUsers.Clear();
        SelectedUsers.Clear();
    }

    private async Task RemoveUser(string userCode)
    {
        if (string.IsNullOrWhiteSpace(userCode) || string.IsNullOrWhiteSpace(_currentGroupCode))
        {
            await ShowErrorAsyncNotification("User code and group code are required.");
            return;
        }

        try
        {
            var groupId = new SMSOrganizationalGroupID(_currentGroupCode);
            var command = new RemoveUserFromOrganizationalGroupCommand(userCode, groupId);
            var result = await _mediator.SendAsync(command, CancellationToken.None);

            if (result.IsSuccess)
            {
                await ShowSuccessAsyncNotification("User removed from group successfully.");
                await LoadGroupMembersAsync(_currentGroupCode);
                StateHasChanged(); // Refresh the modal
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to remove user from group.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error removing user {UserCode} from group {GroupCode}", userCode, _currentGroupCode);
            await ShowErrorAsyncNotification("Error removing user from group. Please try again.");
        }
    }

    private async Task AssignMultipleUsers()
    {
        if (string.IsNullOrWhiteSpace(_currentGroupCode) || !SelectedUsers.Any(s => s.Value))
        {
            await ShowErrorAsyncNotification("Group code and at least one user must be selected.");
            return;
        }

        try
        {
            var selectedUserCodes = SelectedUsers.Where(s => s.Value).Select(s => s.Key).ToArray();
            int successCount = 0;
            int failureCount = 0;

            foreach (var userCode in selectedUserCodes)
            {
                try
                {
                    var groupId = new SMSOrganizationalGroupID(_currentGroupCode);
                    var command = new AssignUserToOrganizationalGroupCommand(userCode, groupId);
                    var result = await _mediator.SendAsync(command, CancellationToken.None);

                    if (result.IsSuccess)
                        successCount++;
                    else
                    {
                        _logger.LogWarning("Failed to assign user {UserCode} to organizational group {GroupCode}: {Error}", userCode, _currentGroupCode, result.Error?.Message);
                        failureCount++;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error assigning user {UserCode} to group {GroupCode}", userCode, _currentGroupCode);
                    failureCount++;
                }
            }

            if (successCount > 0)
            {
                var message = $"Successfully assigned {successCount} user(s) to group.";
                if (failureCount > 0)
                    message += $" {failureCount} assignment(s) failed.";
                await ShowSuccessAsyncNotification(message);

                await LoadGroupMembersAsync(_currentGroupCode);
                StateHasChanged(); // Refresh the modal
            }
            else
            {
                await ShowErrorAsyncNotification("Failed to assign users to group. Please verify allowed companies and user company values.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error assigning multiple users to group {GroupCode}", _currentGroupCode);
            await ShowErrorAsyncNotification("Error assigning users to group. Please try again.");
        }
    }

    private async Task AssignSingleUser(string userCode)
    {
        if (string.IsNullOrWhiteSpace(userCode) || string.IsNullOrWhiteSpace(_currentGroupCode))
        {
            await ShowErrorAsyncNotification("User code and group code are required.");
            return;
        }

        try
        {
            var groupId = new SMSOrganizationalGroupID(_currentGroupCode);
            var command = new AssignUserToOrganizationalGroupCommand(userCode, groupId);
            var result = await _mediator.SendAsync(command, CancellationToken.None);

            if (result.IsSuccess)
            {
                await ShowSuccessAsyncNotification("User assigned to group successfully.");
                await LoadGroupMembersAsync(_currentGroupCode);
                StateHasChanged(); // Refresh the modal
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to assign user to group.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error assigning user {UserCode} to group {GroupCode}", userCode, _currentGroupCode);
            await ShowErrorAsyncNotification("Error assigning user to group. Please try again.");
        }
    }

    private static bool IsUserInAllowedCompany(string? userCompany, HashSet<string> allowedCompanies)
    {
        if (string.IsNullOrWhiteSpace(userCompany))
        {
            return false;
        }

        var companyValue = userCompany.Trim();
        if (allowedCompanies.Contains(companyValue))
        {
            return true;
        }

        var resolvedCompany = SMSCompany.FromValue(companyValue) ?? SMSCompany.FromCompany(companyValue);
        if (resolvedCompany is null)
        {
            return false;
        }

        return allowedCompanies.Contains(resolvedCompany.Value)
            || allowedCompanies.Contains(resolvedCompany.Company);
    }

    private static string GetAuthorityLevelDisplay(int? authorityLevel)
    {
        if (!authorityLevel.HasValue || authorityLevel.Value <= 0)
        {
            return "No authority level";
        }

        var resolvedLevel = SMSOrganizationalLevel.GetAllValues()
            .FirstOrDefault(level => level.AuthorityLevel == authorityLevel.Value);
        if (resolvedLevel is not null)
        {
            return $"{resolvedLevel.Name} ({resolvedLevel.Category} - Level {resolvedLevel.AuthorityLevel})";
        }

        return $"Level {authorityLevel.Value}";
    }

    #endregion

    #region Dropdown Initialization

    private void InitializeDropdownOptions()
    {
        // Initialize group type options
        GroupTypeOptions = new List<DropdownOption>
        {
             new("", "-- Select Group Type --"),
            new("TEAM", "Team"),
            new("COMMITTEE", "Committee"),
            new("EXECUTIVES", "Executive"),
            new("MANAGERS", "Managers"),
            new("FUNCTIONAL", "Functional")
        };

        // Initialize authority level options from SMSOrganizationalLevel enum
        AuthorityLevelOptions = new List<DropdownOption>
        {
            new("", "-- Select Authority Level --") // Add empty option for default
        };

        // Get all organizational levels from the enum and sort by authority level (highest first)
        var organizationalLevels = SMSOrganizationalLevel.GetAllValues()
            .Where(level => level != SMSOrganizationalLevel.UnassignedLevel) // Exclude unassigned
            .OrderByDescending(level => level.AuthorityLevel)
            .ToList();

        // Add each organizational level to the dropdown options
        foreach (var level in organizationalLevels)
        {
            // Format: "Name (Category - Level X)" for better clarity
            var displayText = $"{level.Name} ({level.Category} - Level {level.AuthorityLevel})";
            AuthorityLevelOptions.Add(new DropdownOption(level.Value, displayText));
        }

        // Debug log to show what organizational levels were loaded
        _logger.LogInformation("Loaded {Count} organizational levels for dropdown: {Levels}",
            organizationalLevels.Count,
            string.Join(", ", organizationalLevels.Select(l => $"{l.Name} (Level {l.AuthorityLevel})")));
    }

    #endregion
}


