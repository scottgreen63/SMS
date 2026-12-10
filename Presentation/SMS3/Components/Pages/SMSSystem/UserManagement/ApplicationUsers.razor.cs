using SMS_Application.Interfaces;
using SMS_Application.Commands;
using SMS_Application.Queries;

using SMS_Domain.Events;
using SMS_Domain.ValueObjects;
using SMS_Domain.Errors;

using SMS_Shared.Common;
using SMS_Shared.Configuration;

using SMS3.Components.Shared.UIHelpers;
using SMS3.Components.Shared;
using SMS3.Configuration.Extensions;
using SMS3.Hubs.Contracts;
using SMS_Infrastructure.Interfaces;

namespace SMS3.Components.Pages.SMSSystem.UserManagement;

/// <summary>
/// Code-behind for Application Users management page
/// Provides comprehensive user management capabilities for SMS Application Users
/// ? FIXED: Removed manual audit field assignments - pipeline handles automatically
/// </summary>
public partial class ApplicationUsers : ComponentBase, IEventReceiver, IDisposable
{
    private sealed class LookupOption
    {
        public string Value { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
    }

    private void OnEditUserRoleCodeChanged(string? value)
    {
        _editUserRoleCode = value?.Trim() ?? string.Empty;
        StateHasChanged();
    }

    private void OnNewCompanyChanged(string? value)
    {
        _newUser.Company = value?.Trim() ?? string.Empty;
        StateHasChanged();
    }

    private void OnNewOrganizationChanged(string? value)
    {
        _newUser.Organization = value?.Trim() ?? string.Empty;
        StateHasChanged();
    }

    private void OnNewTitleChanged(string? value)
    {
        _newUser.Title = value?.Trim() ?? string.Empty;
        StateHasChanged();
    }

    private void OnNewUserRoleCodeChanged(string? value)
    {
        _newUserRoleCode = value?.Trim() ?? string.Empty;
        StateHasChanged();
    }

    private void OnEditCompanyChanged(string? value)
    {
        _editUser.Company = value?.Trim() ?? string.Empty;
        StateHasChanged();
    }

    private void OnEditOrganizationChanged(string? value)
    {
        _editUser.Organization = value?.Trim() ?? string.Empty;
        StateHasChanged();
    }

    private void OnEditTitleChanged(string? value)
    {
        _editUser.Title = value?.Trim() ?? string.Empty;
        StateHasChanged();
    }

    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;
    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private ILogger<ApplicationUsers> _logger { get; set; } = default!;
    [Inject] private NavigationManager _navigation { get; set; } = default!;
    [Inject] private DialogService _dialogService { get; set; } = default!;
    [Inject] private IBaseEventBus _eventBus { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;
    [Inject] private ILiveUpdatesPublisher _liveUpdatesPublisher { get; set; } = default!;
    [Inject] private IRecordLockLeaseCoordinator _recordLockLeaseCoordinator { get; set; } = default!;
    [Inject] private ISMSCompanyRepository _companyRepository { get; set; } = default!;
    [Inject] private ISMSOrganizationRepository _organizationRepository { get; set; } = default!;
    [Inject] private ISMSJobTitleRepository _jobTitleRepository { get; set; } = default!;

    // Route parameter for edit mode
    [Parameter] public string? Id { get; set; }

    // Data Properties - renamed to avoid conflict
    private List<SMSApplicationUser> ApplicationUsersList { get; set; } = new();
    private bool _showInactiveUsers { get; set; }
    private IEnumerable<SMSApplicationUser> FilteredApplicationUsers =>
        _showInactiveUsers
            ? ApplicationUsersList
            : ApplicationUsersList.Where(user => user.IsActive);
    private int InactiveUserCount => ApplicationUsersList.Count(user => !user.IsActive);
    private List<SMSUserRole> UserRoles { get; set; } = new();
    private SMSApplicationUser? _currentUser { get; set; }
    private bool _isEditMode { get; set; }

    // Password Modal Properties for Shared Component
    private bool _showPasswordModal { get; set; }
    private string _passwordUserCode { get; set; } = string.Empty;
    private string _passwordUserDisplayName { get; set; } = string.Empty;

    // ?? NEW: Role Assignment Properties
    private bool _showRoleAssignmentModal { get; set; }
    private string _roleAssignmentUserCode { get; set; } = string.Empty;
    private string _roleAssignmentUserDisplayName { get; set; } = string.Empty;
    private string? _currentUserRoleCode { get; set; }
    private string? _selectedRoleCode { get; set; }
    private List<SMSUserRole> AvailableRoles { get; set; } = new();

    // Dynamically get all unique modules from available roles' permissions
    private IEnumerable<string> _smsModules =>
        AvailableRoles
            .Where(role => role.Permissions is not null)
            .SelectMany(role => role.Permissions)
            .Where(permission => !string.IsNullOrWhiteSpace(permission.SMSModule))
            .Select(permission => permission.SMSModule!)
            .Distinct()
            .OrderBy(module => module);

    // Group Management Properties
    private bool _showGroupsModal { get; set; } = false;
    private string _groupManagementUserCode { get; set; } = string.Empty;
    private string _groupManagementUserDisplayName { get; set; } = string.Empty;
    private List<SMSApplicationGroup> AllApplicationGroups { get; set; } = new();
    private List<SMSApplicationGroup> UserCurrentGroups { get; set; } = new();
    private List<SMSApplicationGroup> AvailableGroups { get; set; } = new();
    private Dictionary<string, bool> SelectedGroups { get; set; } = new();

    // Form State (entity-backed)
    private SMSApplicationUser _editUser = CreateEmptyApplicationUser();
    private SMSApplicationUser _newUser = CreateEmptyApplicationUser();
    private string _editFirstName { get; set; } = string.Empty;
    private string _editLastName { get; set; } = string.Empty;
    private string _newFirstName { get; set; } = string.Empty;
    private string _newLastName { get; set; } = string.Empty;
    private string _newUserName { get; set; } = string.Empty;
    private string GeneratedApplicationUserName => UserName.BuildApplicationUserName(_newFirstName, _newLastName);
    private string _newPassword { get; set; } = string.Empty;
    private string _confirmPassword { get; set; } = string.Empty;
    private string _newUserRoleCode { get; set; } = string.Empty;
    private string _editUserRoleCode { get; set; } = string.Empty;

    // Create Modal Properties
    private bool _showCreateModal { get; set; }
    private bool _isSaving { get; set; }

    private bool _createValidationActive;
    private bool _editValidationActive;
    private bool _isCreateFirstNameValid = true;
    private bool _isCreateLastNameValid = true;
    private bool _isCreateUserNameValid = true;
    private bool _isCreateContactEmailValid = true;
    private bool _isCreatePasswordValid = true;
    private bool _isCreateConfirmPasswordValid = true;
    private bool _isCreateRoleValid = true;
    private bool _isEditFirstNameValid = true;
    private bool _isEditLastNameValid = true;
    private bool _isEditContactEmailValid = true;
    private bool _isEditRoleValid = true;

    // Component References
    private RadzenDataGrid<SMSApplicationUser>? _usersGrid;
    private readonly HashSet<string> _lockedRecordKeys = new(StringComparer.OrdinalIgnoreCase);
    private string _activeEditLockKey = string.Empty;

    protected override async Task OnInitializedAsync()
    {
        EventBusDispatcher.Register(this, _currentUserService?.UserCode ?? string.Empty, BuildCurrentSessionKey());
        _logger.LogInformation("OnInitializedAsync called with Id: {Id}", Id ?? "NULL");
        
        await LoadDataAsync();

        // Check if we're in edit mode
        if (!string.IsNullOrWhiteSpace(Id))
        {
            _logger.LogInformation("Calling LoadUserForEdit from OnInitializedAsync with Id: {Id}", Id);
            await LoadUserForEdit(Id);
        }
        else
        {
            _logger.LogInformation("No Id parameter, staying in list mode");
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        _logger.LogInformation("OnParametersSetAsync called with Id: {Id}, IsEditMode: {IsEditMode}", 
            Id ?? "NULL", _isEditMode);
            
        if (!string.IsNullOrWhiteSpace(Id) && !_isEditMode)
        {
            _logger.LogInformation("Calling LoadUserForEdit from OnParametersSetAsync with Id: {Id}", Id);
            await LoadUserForEdit(Id);
        }
        else if (string.IsNullOrWhiteSpace(Id) && _isEditMode)
        {
            _logger.LogInformation("Cancelling edit mode from OnParametersSetAsync");
            await CancelEdit();
        }
    }

    public void Dispose()
    {
        EventBusDispatcher.Unregister(this);
        _recordLockLeaseCoordinator.StopHeartbeat(BuildCurrentSessionKey());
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
            || !lockKey.StartsWith("ApplicationUser:", StringComparison.OrdinalIgnoreCase))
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
                if (_usersGrid is not null)
                {
                    await _usersGrid.Reload();
                }
            }

            StateHasChanged();
        });
    }

    #region Data Loading

    private async Task LoadDataAsync()
    {
        try
        {
            await LoadLookupOptionsAsync();

            // Load Application Users
            var applicationUsersQuery = new GetAllSMSApplicationUsersQuery();
            var applicationUsersResult = await _mediator.SendAsync(applicationUsersQuery, CancellationToken.None);
            ApplicationUsersList = applicationUsersResult.IsSuccess ?
                applicationUsersResult.Value?.ToList() ?? new List<SMSApplicationUser>() :
                new List<SMSApplicationUser>();
            // Load Application Groups for group management
            var groupsQuery = new GetAllSMSApplicationGroupsQuery();
            var groupsResult = await _mediator.SendAsync(groupsQuery, CancellationToken.None);
            AllApplicationGroups = groupsResult.IsSuccess ?
                groupsResult.Value?.ToList() ?? new List<SMSApplicationGroup>() :
                new List<SMSApplicationGroup>();

            // ?? NEW: Load User Roles for assignment
            var userRolesQuery = new GetAllSMSUserRolesQuery();
            var userRolesResult = await _mediator.SendAsync(userRolesQuery, CancellationToken.None);
            AvailableRoles = userRolesResult.IsSuccess ?
                userRolesResult.Value?.ToList() ?? new List<SMSUserRole>() :
                new List<SMSUserRole>();

            _logger.LogInformation("Loaded {UserCount} application users, {GroupCount} groups, and {RoleCount} roles",
                ApplicationUsersList.Count, AllApplicationGroups.Count, AvailableRoles.Count);

            StateHasChanged();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading application users data");
            await ShowErrorAsyncNotification("Error loading data. Please refresh the page.");
        }
    }

    private async Task LoadUserForEdit(string id)
    {
        try
        {
            _logger.LogInformation("LoadUserForEdit called with ID: {Id}", id);
            
            var getUserQuery = new GetSMSApplicationUserByCodeQuery(id);
            var userResult = await _mediator.SendAsync(getUserQuery, CancellationToken.None);

            _logger.LogInformation("Query result - Success: {IsSuccess}, User found: {UserFound}", 
                userResult.IsSuccess, userResult.Value is not null);

            if (userResult.IsFailure || userResult.Value is null)
            {
                _logger.LogWarning("User not found for ID: {Id}", id);
                await ShowErrorAsyncNotification($"User not found: {id}");
                _navigation.NavigateTo("/SMSSystem/UserManagement/ApplicationUsers");
                return;
            }

            _currentUser = userResult.Value;
            _isEditMode = true;

            _logger.LogInformation("Edit mode set - CurrentUser: {UserCode}, IsEditMode: {IsEditMode}", 
                _currentUser?.Code, _isEditMode);

            // Populate edit form
            _editUser = new SMSApplicationUser(new SMSApplicationUserID(_currentUser?.Code ?? "AU-0000"))
            {
                Company = ResolveDropdownValue(NormalizeCompanySelection(_currentUser?.Company), CompanyOptions),
                Organization = ResolveDropdownValue(NormalizeOrganizationSelection(_currentUser?.Organization), OrganizationOptions),
                Title = ResolveDropdownValue(NormalizeTitleSelection(_currentUser?.Title), TitleOptions),
                ContactEmail = _currentUser?.ContactEmail ?? string.Empty,
                JobFunction = _currentUser?.JobFunction ?? string.Empty,
                IsActive = _currentUser?.IsActive ?? true,
                TwoFactorEnabled = _currentUser?.TwoFactorEnabled ?? false,
                SMSUserType = SMSUserType.Application
            };
            _editFirstName = _currentUser?.FirstName?.Value ?? string.Empty;
            _editLastName = _currentUser?.LastName?.Value ?? string.Empty;

            // Set the role code for dropdown binding
            _editUserRoleCode = _currentUser?.UserRole?.Code ?? string.Empty;

            _logger.LogInformation("Edit form populated - FirstName: {FirstName}, LastName: {LastName}, RoleCode: {RoleCode}", 
                _editUser.FirstName, _editUser.LastName, _editUserRoleCode);

            StateHasChanged();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading user for edit: {UserId}", id);
            await ShowErrorAsyncNotification("An error occurred while loading the user for editing.");
            
            // Navigate back to main list on error
            _navigation.NavigateTo("/SMSSystem/UserManagement/ApplicationUsers");
        }
    }

    #endregion

    #region ?? NEW: Role Assignment Methods
    private bool IsPermissionGranted(SMSUserRole role, string module, string action)
    {
        if (role?.Permissions is null) return false;

        var permission = role.Permissions.FirstOrDefault(p => p.SMSModule == module);
        return action switch
        {
            "Create" => permission?.Create == true,
            "Read" => permission?.Read == true,
            "Update" => permission?.Update == true,
            "Delete" => permission?.Delete == true,
            _ => false
        };
    }
    private void OpenRoleAssignmentModal(string userCode, string userDisplayName, string? currentRoleCode = null)
    {
        _roleAssignmentUserCode = userCode;
        _roleAssignmentUserDisplayName = userDisplayName;
        _currentUserRoleCode = currentRoleCode;
        _selectedRoleCode = currentRoleCode;
        _showRoleAssignmentModal = true;
        StateHasChanged();
    }

    private void CloseRoleAssignmentModal()
    {
        _showRoleAssignmentModal = false;
        _roleAssignmentUserCode = string.Empty;
        _roleAssignmentUserDisplayName = string.Empty;
        _currentUserRoleCode = null;
        _selectedRoleCode = null;
        StateHasChanged();
    }

    private async Task AssignUserRole()
    {
        if (string.IsNullOrEmpty(_roleAssignmentUserCode) || string.IsNullOrEmpty(_selectedRoleCode))
        {
            await ShowErrorAsyncNotification("Invalid user or role selection.");
            return;
        }

        try
        {
            _isSaving = true;
            StateHasChanged();

            // Get the user
            var userQuery = new GetSMSApplicationUserByCodeQuery(_roleAssignmentUserCode);
            var userResult = await _mediator.SendAsync(userQuery, CancellationToken.None);

            if (userResult.IsFailure || userResult.Value is null)
            {
                await ShowErrorAsyncNotification("User not found.");
                return;
            }

            var user = userResult.Value;

            // Get the selected role
            var selectedRole = AvailableRoles.FirstOrDefault(r => r.Code == _selectedRoleCode);
            if (selectedRole is null)
            {
                await ShowErrorAsyncNotification("Selected role not found.");
                return;
            }
            user.SMSUserType = SMSUserType.Application;
            
            // ? FIXED: Only set business fields - let pipeline handle audit fields
            user.UserRole = selectedRole;
            // ? REMOVED: user.UpdatedBy = _currentUserService?.UserDisplayName;
            // ? REMOVED: user.UpdatedDate = DateTime.Now;

            // Update user - pipeline will automatically set UpdatedBy/UpdatedDate
            var updateCommand = new UpdateSMSApplicationUserCommand(user);
            var updateResult = await _mediator.SendAsync(updateCommand, CancellationToken.None);

            if (updateResult.IsSuccess)
            {
                await ShowSuccessAsyncNotification($"Role '{selectedRole.Name}' successfully assigned to {_roleAssignmentUserDisplayName}.");

                // Refresh data and close modal
                await LoadDataAsync();
                CloseRoleAssignmentModal();
            }
            else
            {
                await ShowErrorAsyncNotification($"Failed to assign role: {updateResult.Error?.Message}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error assigning role to user {UserCode}", _roleAssignmentUserCode);
            await ShowErrorAsyncNotification("An error occurred while assigning the role. Please try again.");
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    private async Task RemoveUserRole()
    {
        if (string.IsNullOrEmpty(_roleAssignmentUserCode))
        {
            await ShowErrorAsyncNotification("Invalid user selection.");
            return;
        }

        try
        {
            _isSaving = true;
            StateHasChanged();

            // Get the user
            var userQuery = new GetSMSApplicationUserByCodeQuery(_roleAssignmentUserCode);
            var userResult = await _mediator.SendAsync(userQuery, CancellationToken.None);

            if (userResult.IsFailure || userResult.Value is null)
            {
                await ShowErrorAsyncNotification("User not found.");
                return;
            }

            var user = userResult.Value;

            // ? FIXED: Only set business fields - let pipeline handle audit fields
            user.UserRole = null!; // Explicitly assign null with null-forgiving operator
            // ? REMOVED: user.UpdatedBy = _currentUserService?.UserDisplayName;
            // ? REMOVED: user.UpdatedDate = DateTime.Now;

            // Update user - pipeline will automatically set UpdatedBy/UpdatedDate
            var updateCommand = new UpdateSMSApplicationUserCommand(user);
            var updateResult = await _mediator.SendAsync(updateCommand, CancellationToken.None);

            if (updateResult.IsSuccess)
            {
                await ShowSuccessAsyncNotification($"Role successfully removed from {_roleAssignmentUserDisplayName}.");

                // Refresh data and close modal
                await LoadDataAsync();
                CloseRoleAssignmentModal();
            }
            else
            {
                await ShowErrorAsyncNotification($"Failed to remove role: {updateResult.Error?.Message}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error removing role from user {UserCode}", _roleAssignmentUserCode);
            await ShowErrorAsyncNotification("An error occurred while removing the role. Please try again.");
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    #endregion

    #region CRUD Operations

    private async Task ShowCreateDialog()
    {
        _newUser = CreateEmptyApplicationUser();
        _newFirstName = string.Empty;
        _newLastName = string.Empty;
        _newUserName = string.Empty;
        _newPassword = string.Empty;
        _confirmPassword = string.Empty;
        _newUserRoleCode = string.Empty;
        _newIsActive = true; // ADDED: Initialize the property
        ResetCreateValidationState();
        _showCreateModal = true;
        StateHasChanged();
    }

    private async Task CreateUser()
    {
        _createValidationActive = true;
        _newUserName = GeneratedApplicationUserName;

        if (!ValidateCreateForm(out var validationErrors))
        {
            await ShowValidationErrorsAsync(validationErrors);
            return;
        }

        try
        {
            _isSaving = true;
            StateHasChanged();

            // Get selected role (required)
            SMSUserRole? selectedRole = null;
            if (!string.IsNullOrEmpty(_newUserRoleCode))
            {
                selectedRole = AvailableRoles.FirstOrDefault(r => r.Code == _newUserRoleCode);
            }

            if (selectedRole is null)
            {
                await ShowErrorAsyncNotification("SMS User Role/Permissions is required.");
                return;
            }

            var firstNameResult = FirstName.Create(_newFirstName);
            var lastNameResult = LastName.Create(_newLastName);
            var userNameResult = UserName.Create(_newUserName);
            var passwordResult = Password.Create(_newPassword);

            if (firstNameResult.IsFailure)
            {
                await ShowValidationErrorsAsync(new[] { firstNameResult.Error.Message });
                return;
            }

            if (lastNameResult.IsFailure)
            {
                await ShowValidationErrorsAsync(new[] { lastNameResult.Error.Message });
                return;
            }

            if (userNameResult.IsFailure)
            {
                await ShowValidationErrorsAsync(new[] { userNameResult.Error.Message });
                return;
            }

            if (passwordResult.IsFailure)
            {
                await ShowValidationErrorsAsync(new[] { passwordResult.Error.Message });
                return;
            }

            // Create user entity
            var userId = new SMSApplicationUserID($"AU-0000");
            var user = new SMSApplicationUser(userId)
            {
                Code = userId.Value,
                FirstName = firstNameResult.Value,
                LastName = lastNameResult.Value,
                UserName = userNameResult.Value,
                ContactEmail = string.IsNullOrWhiteSpace(_newUser.ContactEmail) ? string.Empty : _newUser.ContactEmail.Trim(),
                Password = passwordResult.Value,
                Company = _newUser.Company,
                Organization = _newUser.Organization,
                Title = _newUser.Title,
                JobFunction = _newUser.JobFunction,
                UserRole = selectedRole,
                TwoFactorEnabled = _newUser.TwoFactorEnabled, // ?? NEW: Set 2FA requirement
                IsActive = _newIsActive, // UPDATED: Use NewIsActive property
                SMSUserType = SMSUserType.Application
                // ? FIXED: Removed manual audit field assignments
                // ? REMOVED: CreatedBy = _currentUserService?.UserDisplayName,
                // ? REMOVED: CreatedDate = DateTime.Now
            };

            // Create user - pipeline will automatically set CreatedBy/CreatedDate
            var command = new CreateSMSApplicationUserCommand(user);
            var result = await _mediator.SendAsync(command, CancellationToken.None);

            if (result.IsSuccess)
            {
                var roleText = selectedRole is not null ? $" with role '{selectedRole.Name}'" : "";
                await ShowSuccessAsyncNotification($"Application user '{_newFirstName} {_newLastName}' created successfully{roleText}!");
                CloseCreateModal();
                await LoadDataAsync();
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to create application user.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating application user");
            await ShowErrorAsyncNotification("Error creating application user. Please try again.");
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    private void CloseCreateModal()
    {
        _showCreateModal = false;
        _newUser = CreateEmptyApplicationUser();
        _newFirstName = string.Empty;
        _newLastName = string.Empty;
        _newUserName = string.Empty;
        _newPassword = string.Empty;
        _confirmPassword = string.Empty;
        _newUserRoleCode = string.Empty;
        _newIsActive = true; // ADDED: Reset the property
        ResetCreateValidationState();
        StateHasChanged();
    }

    private bool _isCreateFormValid =>
        !string.IsNullOrWhiteSpace(_newFirstName) &&
        !string.IsNullOrWhiteSpace(_newLastName) &&
        !string.IsNullOrWhiteSpace(GeneratedApplicationUserName) &&
        _isCreateContactEmailValid &&
        !string.IsNullOrWhiteSpace(_newPassword) &&
        _newPassword == _confirmPassword &&
        !string.IsNullOrWhiteSpace(_newUserRoleCode);

    private bool _isEditFormValid =>
        !string.IsNullOrWhiteSpace(_editFirstName) &&
        !string.IsNullOrWhiteSpace(_editLastName) &&
        _isEditContactEmailValid &&
        !string.IsNullOrWhiteSpace(_editUserRoleCode);

    private async Task EditUser(string userId)
    {
        try
        {
            var lockKey = BuildRecordLockKey(userId);
            if (!await TryAcquireRecordLockAsync(lockKey, "EditStart").ConfigureAwait(false))
            {
                await ShowInfoAsyncNotification("This user is currently being edited by another session.").ConfigureAwait(false);
                return;
            }

            _logger.LogInformation("Editing user: {UserId}", userId);
            
            // Use regular navigation for edit routes since secure navigation has issues with route parameters
            // TODO: Fix SecureNavigation to properly handle route parameters
            _navigation.NavigateTo($"/SMSSystem/UserManagement/ApplicationUsers/Edit/{userId}");
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("EditOpenFailed").ConfigureAwait(false);
            _logger.LogError(ex, "Error navigating to edit user: {UserId}", userId);
            _ = ShowErrorAsyncNotification("Error opening user editor");
        }
    }

    private async Task UpdateUser()
    {
        try
        {
            _isSaving = true;
            _editValidationActive = true;
            StateHasChanged();

            if (_currentUser is null)
            {
                await ShowErrorAsyncNotification("No user selected for update.");
                return;
            }

            var title = string.IsNullOrWhiteSpace(_editUser.Title)
                ? string.Empty
                : _editUser.Title;

            var organization = string.IsNullOrWhiteSpace(_editUser.Organization)
                ? string.Empty
                : _editUser.Organization;

            if (!ValidateEditForm(out var validationErrors))
            {
                await ShowValidationErrorsAsync(validationErrors);
                return;
            }

            var firstNameResult = FirstName.Create(_editFirstName);
            var lastNameResult = LastName.Create(_editLastName);

            if (firstNameResult.IsFailure)
            {
                await ShowValidationErrorsAsync(new[] { firstNameResult.Error.Message });
                return;
            }

            if (lastNameResult.IsFailure)
            {
                await ShowValidationErrorsAsync(new[] { lastNameResult.Error.Message });
                return;
            }

            // ? FIXED: Only update business fields - let pipeline handle audit fields
            _currentUser.FirstName = firstNameResult.Value;
            _currentUser.LastName = lastNameResult.Value;
            _currentUser.Company = _editUser.Company;
            _currentUser.Organization = organization;
            _currentUser.Title = title;
            _currentUser.JobFunction = _editUser.JobFunction;
            _currentUser.ContactEmail = string.IsNullOrWhiteSpace(_editUser.ContactEmail) ? string.Empty : _editUser.ContactEmail.Trim();
            _currentUser.SMSUserType = SMSUserType.Application;
            _currentUser.IsActive = _currentUser.IsActive;
            _currentUser.TwoFactorEnabled = _currentUser.TwoFactorEnabled;
            
            // Update role if changed
            if (string.IsNullOrWhiteSpace(_editUserRoleCode))
            {
                await ShowErrorAsyncNotification("SMS User Role/Permissions is required.");
                return;
            }

            var selectedRole = AvailableRoles.FirstOrDefault(r => r.Code == _editUserRoleCode);
            if (selectedRole is null)
            {
                await ShowErrorAsyncNotification("Selected SMS User Role/Permissions was not found.");
                return;
            }

            _currentUser.UserRole = selectedRole;
            
            // ? REMOVED: Manual audit field assignments
            // CurrentUser.UpdatedBy = _currentUserService?.UserDisplayName;
            // CurrentUser.UpdatedDate = DateTime.Now;

            // Update user - pipeline will automatically set UpdatedBy/UpdatedDate
            var updateCommand = new UpdateSMSApplicationUserCommand(_currentUser);
            var result = await _mediator.SendAsync(updateCommand, CancellationToken.None);

            if (result.IsSuccess)
            {
                await ReleaseActiveRecordLockAsync("EditSaved");
                await ShowSuccessAsyncNotification($"User '{_currentUser.UserName.Value}' has been updated successfully!");
                
                // Reset form state
                _isEditMode = false;
                _currentUser = null;
            ResetEditValidationState();
                
                // Navigate back to main list with success
                _navigation.NavigateToSecure("/SMSSystem/UserManagement/ApplicationUsers");
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to update application user.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating application user: {UserId}", _currentUser?.Code);
            await ShowErrorAsyncNotification("Error updating application user. Please try again.");
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    private async Task ShowDeleteDialog(string userId, string displayName)
    {
        var result = await _dialogService.Confirm($"Are you sure you want to delete the user '{displayName}'?",
            "Confirm Delete",
            new ConfirmOptions
            {
                OkButtonText = "Delete",
                CancelButtonText = "Cancel",
                AutoFocusFirstElement = true
            });

        if (result == true)
        {
            await DeleteUser(userId);
        }
    }

    private async Task DeleteUser(string userId)
    {
        try
        {
            var applicationUserId = new SMSApplicationUserID(userId);
            var command = new DeleteSMSApplicationUserCommand(applicationUserId);
            var result = await _mediator.SendAsync(command, CancellationToken.None);

            if (result.IsSuccess)
            {
                await ShowSuccessAsyncNotification("Application user deleted successfully.");
                await LoadDataAsync();
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to delete application user.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting application user: {UserId}", userId);
            await ShowErrorAsyncNotification("Error deleting application user. Please try again.");
        }
    }

    #endregion

    #region Password Management

    private void OpenPasswordChangeModal(string userCode, string displayName)
    {
        _passwordUserCode = userCode;
        _passwordUserDisplayName = displayName;
        _showPasswordModal = true;
        StateHasChanged();
    }

    private void ClosePasswordChangeModal()
    {
        _showPasswordModal = false;
        _passwordUserCode = string.Empty;
        _passwordUserDisplayName = string.Empty;
        StateHasChanged();
    }

    private async Task OnPasswordChangedSuccess()
    {
        // Password was changed successfully by the modal
        await ShowSuccessAsyncNotification($"Password updated successfully for {_passwordUserDisplayName}.");
    }

    private async Task ShowPasswordDialog(string userId, string displayName)
    {
        // Legacy method - replaced with OpenPasswordChangeModal
        OpenPasswordChangeModal(userId, displayName);
    }

    #endregion

    #region _navigation & UI

    private async Task CancelEdit()
    {
        await ReleaseActiveRecordLockAsync("EditCanceled");
        _isEditMode = false;
        _currentUser = null;
        _editUserRoleCode = string.Empty;
        _editUser = CreateEmptyApplicationUser();
        _editFirstName = string.Empty;
        _editLastName = string.Empty;
        ResetEditValidationState();
        _navigation.NavigateToSecure("/SMSSystem/UserManagement/ApplicationUsers");
    }

    private void NavigateToUserManagement()
    {
        _navigation.NavigateToSecure("/SMSSystem/UserManagement");
    }

    private bool ValidateCreateForm(out List<string> validationErrors)
    {
        validationErrors = new List<string>();
        _newUserName = GeneratedApplicationUserName;

        var firstNameResult = FirstName.Create(_newFirstName ?? string.Empty);
        _isCreateFirstNameValid = firstNameResult.IsSuccess;
        if (firstNameResult.IsFailure)
        {
            validationErrors.Add(firstNameResult.Error.Message);
        }

        var lastNameResult = LastName.Create(_newLastName ?? string.Empty);
        _isCreateLastNameValid = lastNameResult.IsSuccess;
        if (lastNameResult.IsFailure)
        {
            validationErrors.Add(lastNameResult.Error.Message);
        }

        var userNameResult = UserName.Create(_newUserName ?? string.Empty);
        var isApplicationUserNameFormatValid = UserName.IsValidApplicationUserNameFormat(_newUserName ?? string.Empty);
        _isCreateUserNameValid = userNameResult.IsSuccess && isApplicationUserNameFormatValid;
        if (userNameResult.IsFailure)
        {
            validationErrors.Add(userNameResult.Error.Message);
        }
        else if (!isApplicationUserNameFormatValid)
        {
            validationErrors.Add("Generated username must match format firstname.lastname (lowercase, no spaces).");
        }

        _isCreateContactEmailValid = IsValidOptionalEmail(_newUser.ContactEmail);
        if (!_isCreateContactEmailValid)
        {
            validationErrors.Add("Contact Email must be a valid email address.");
        }

        var passwordResult = Password.Create(_newPassword ?? string.Empty);
        _isCreatePasswordValid = passwordResult.IsSuccess;
        if (passwordResult.IsFailure)
        {
            validationErrors.Add(passwordResult.Error.Message);
        }

        _isCreateConfirmPasswordValid = !string.IsNullOrWhiteSpace(_confirmPassword)
            && string.Equals(_newPassword, _confirmPassword, StringComparison.Ordinal);
        if (!_isCreateConfirmPasswordValid)
        {
            validationErrors.Add("Password and Confirm Password must match.");
        }

        _isCreateRoleValid = !string.IsNullOrWhiteSpace(_newUserRoleCode);
        if (!_isCreateRoleValid)
        {
            validationErrors.Add(DomainErrors.SMSApplicationUserError.ApplicationRoleRequired.Message);
        }

        return validationErrors.Count == 0;
    }

    private bool ValidateEditForm(out List<string> validationErrors)
    {
        validationErrors = new List<string>();

        var firstNameResult = FirstName.Create(_editFirstName ?? string.Empty);
        _isEditFirstNameValid = firstNameResult.IsSuccess;
        if (firstNameResult.IsFailure)
        {
            validationErrors.Add(firstNameResult.Error.Message);
        }

        var lastNameResult = LastName.Create(_editLastName ?? string.Empty);
        _isEditLastNameValid = lastNameResult.IsSuccess;
        if (lastNameResult.IsFailure)
        {
            validationErrors.Add(lastNameResult.Error.Message);
        }

        _isEditContactEmailValid = IsValidOptionalEmail(_editUser.ContactEmail);
        if (!_isEditContactEmailValid)
        {
            validationErrors.Add("Contact Email must be a valid email address.");
        }

        _isEditRoleValid = !string.IsNullOrWhiteSpace(_editUserRoleCode);
        if (!_isEditRoleValid)
        {
            validationErrors.Add(DomainErrors.SMSApplicationUserError.ApplicationRoleRequired.Message);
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
        _isCreateFirstNameValid = true;
        _isCreateLastNameValid = true;
        _isCreateUserNameValid = true;
        _isCreateContactEmailValid = true;
        _isCreatePasswordValid = true;
        _isCreateConfirmPasswordValid = true;
        _isCreateRoleValid = true;
    }

    private void ResetEditValidationState()
    {
        _editValidationActive = false;
        _isEditFirstNameValid = true;
        _isEditLastNameValid = true;
        _isEditContactEmailValid = true;
        _isEditRoleValid = true;
    }

    private async Task ExportUsers()
    {
        // TODO: Implement export functionality
        await ShowInfoAsyncNotification("Export functionality will be implemented soon.");
    }

    #endregion

    #region Notifications (EventBus-Driven)

    private async Task ShowSuccessAsyncNotification(string message)
    {
        await _notificationHelper.ShowSuccessAsync(message);
    }

    private async Task ShowErrorAsyncNotification(string message)
    {
        await _notificationHelper.ShowErrorAsync(message);
    }

    private async Task ShowInfoAsyncNotification(String message)
    {
        await _notificationHelper.ShowInfoAsync(message);
    }

    private async Task ShowValidationErrorsAsync(IEnumerable<string> errors)
    {
        var messages = errors
            .Where(error => !string.IsNullOrWhiteSpace(error))
            .Select(error => error.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var message = messages.FirstOrDefault() ?? "Please correct validation errors and try again.";
        await ShowErrorAsyncNotification(message);
    }

    private static string BuildRecordLockKey(string userCode)
    {
        return $"ApplicationUser:{userCode?.Trim()}";
    }

    private bool IsActionLocked(string? userCode)
    {
        if (string.IsNullOrWhiteSpace(userCode))
        {
            return false;
        }

        var lockKey = BuildRecordLockKey(userCode);
        return _lockedRecordKeys.Contains(lockKey) || RecordLockStateStore.IsLockKeyLocked(lockKey);
    }

    private async Task<bool> TryAcquireRecordLockAsync(string lockKey, string action)
    {
        if (_lockedRecordKeys.Contains(lockKey) || RecordLockStateStore.IsLockKeyLocked(lockKey))
        {
            return false;
        }

        _activeEditLockKey = lockKey;
        await _recordLockLeaseCoordinator.OnLockAcquiredAsync(
            BuildCurrentSessionKey(),
            lockKey,
            _currentUserService?.UserCode,
            PublishRecordLockAsync,
            action);
        _lockedRecordKeys.Add(lockKey);
        return true;
    }

    private async Task ReleaseActiveRecordLockAsync(string action)
    {
        var lockKey = _activeEditLockKey;
        if (string.IsNullOrWhiteSpace(lockKey))
        {
            var fallbackUserCode = _currentUser?.Code;
            if (string.IsNullOrWhiteSpace(fallbackUserCode) && !string.IsNullOrWhiteSpace(Id))
            {
                fallbackUserCode = Id;
            }

            if (string.IsNullOrWhiteSpace(fallbackUserCode))
            {
                return;
            }

            lockKey = BuildRecordLockKey(fallbackUserCode);
        }

        _activeEditLockKey = string.Empty;
        await _recordLockLeaseCoordinator.OnLockReleasedAsync(
            BuildCurrentSessionKey(),
            lockKey,
            _currentUserService?.UserCode,
            PublishRecordLockAsync,
            action);
        _lockedRecordKeys.Remove(lockKey);
    }

    private async Task PublishRecordLockAsync(string lockKey, bool isLocked, string action)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = nameof(ApplicationUsers),
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action, _currentUserService?.UserCode),
            EntityType = nameof(SMSApplicationUser),
            EntityCode = lockKey
        });
    }

    private string BuildCurrentSessionKey()
    {
        return $"application-users:{_currentUserService?.UserCode}:{GetHashCode()}";
    }

    #endregion

    #region Helpers

    private static SMSApplicationUser CreateEmptyApplicationUser()
    {
        return new SMSApplicationUser(new SMSApplicationUserID("AU-0000"))
        {
            Code = "AU-0000",
            Company = string.Empty,
            Organization = string.Empty,
            Title = string.Empty,
            JobFunction = string.Empty,
            ContactEmail = string.Empty,
            TwoFactorEnabled = false,
            IsActive = true,
            SMSUserType = SMSUserType.Application
        };
    }

    private static bool IsValidOptionalEmail(string? email)
    {
        return Email.IsValidOptional(email);
    }

    // ADDED: Missing property for NewIsActive binding
    private bool _newIsActive { get; set; } = true;

    private List<LookupOption> _companyOptions = new();
    private List<LookupOption> _organizationOptions = new();
    private List<LookupOption> _titleOptions = new();

    private List<LookupOption> CompanyOptions => _companyOptions;

    private List<LookupOption> OrganizationOptions => _organizationOptions;

    private List<LookupOption> TitleOptions => _titleOptions;

    private async Task LoadLookupOptionsAsync()
    {
        var companyResult = await _companyRepository.GetAllAsync();
        _companyOptions = companyResult.IsSuccess
            ? companyResult.Value?
                .OrderBy(c => c.Company)
                .Select(c => new LookupOption { Value = c.Value, Text = c.Company })
                .ToList() ?? new List<LookupOption>()
            : new List<LookupOption>();

        var organizationResult = await _organizationRepository.GetAllAsync();
        _organizationOptions = organizationResult.IsSuccess
            ? organizationResult.Value?
                .OrderBy(o => o.Name)
                .Select(o => new LookupOption { Value = o.Value, Text = o.Name })
                .ToList() ?? new List<LookupOption>()
            : new List<LookupOption>();

        var titleResult = await _jobTitleRepository.GetAllAsync();
        _titleOptions = titleResult.IsSuccess
            ? titleResult.Value?
                .OrderBy(t => t.Name)
                .Select(t => new LookupOption { Value = t.Value, Text = t.Name })
                .ToList() ?? new List<LookupOption>()
            : new List<LookupOption>();
    }

    private static string NormalizeCompanySelection(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return string.Empty;
        }

        var byValue = SMSCompany.FromValue(rawValue);
        if (byValue is not null)
        {
            return byValue.Value;
        }

        var byName = SMSCompany.FromCompany(rawValue);
        return byName?.Value ?? rawValue;
    }

    private static string NormalizeOrganizationSelection(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return string.Empty;
        }

        var byValue = SMSOrganization.FromValue(rawValue);
        if (byValue is not null)
        {
            return byValue.Value;
        }

        var byName = SMSOrganization.FromName(rawValue);
        return byName?.Value ?? rawValue;
    }

    private static string NormalizeTitleSelection(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return string.Empty;
        }

        var byValue = SMSJobTitle.FromValue(rawValue);
        if (byValue is not null)
        {
            return byValue.Value;
        }

        var byName = SMSJobTitle.FromName(rawValue);
        return byName?.Value ?? rawValue;
    }

    private static string ResolveDropdownValue(string? rawValue, IEnumerable<LookupOption> options)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return string.Empty;
        }

        var trimmed = rawValue.Trim();
        var matchedOption = options.FirstOrDefault(option =>
            string.Equals(option.Value, trimmed, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(option.Text, trimmed, StringComparison.OrdinalIgnoreCase));

        return matchedOption?.Value ?? trimmed;
    }

    
    #endregion

    #region Group Management

    private async Task ManageGroups(string userId, string displayName)
    {
        try
        {
            _groupManagementUserCode = userId;
            _groupManagementUserDisplayName = displayName;

            await LoadUserGroups(userId);
            _showGroupsModal = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening group management for user: {UserId}", userId);
            await ShowErrorAsyncNotification("Error loading user groups. Please try again.");
        }
    }

    private async Task LoadUserGroups(string userId)
    {
        try
        {
            // Load groups that this user is currently assigned to
            var userGroupsQuery = new GetSMSApplicationGroupsByUserCodeQuery(userId);
            var userGroupsResult = await _mediator.SendAsync(userGroupsQuery, CancellationToken.None);
            UserCurrentGroups = userGroupsResult.IsSuccess ?
                userGroupsResult.Value?.ToList() ?? new List<SMSApplicationGroup>() :
                new List<SMSApplicationGroup>();

            // Calculate available groups (groups the user is not currently in)
            var currentGroupCodes = UserCurrentGroups.Select(g => g.Code).ToHashSet();
            AvailableGroups = AllApplicationGroups
                .Where(g => !currentGroupCodes.Contains(g.Code) && g.IsActive)
                .OrderBy(g => g.Name)
                .ToList();

            // Initialize selection tracking
            SelectedGroups.Clear();
            foreach (var group in AvailableGroups)
            {
                SelectedGroups[group.Code] = false;
            }

            _logger.LogInformation("Loaded {CurrentGroupCount} current groups and {AvailableGroupCount} available groups for user {UserId}",
                UserCurrentGroups.Count, AvailableGroups.Count, userId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading groups for user: {UserId}", userId);
            UserCurrentGroups = new List<SMSApplicationGroup>();
            AvailableGroups = AllApplicationGroups.Where(g => g.IsActive).ToList();

            // Initialize selection tracking even on error
            SelectedGroups.Clear();
            foreach (var group in AvailableGroups)
            {
                SelectedGroups[group.Code] = false;
            }
        }
    }

    private void CloseGroupsModal()
    {
        _showGroupsModal = false;
        _groupManagementUserCode = string.Empty;
        _groupManagementUserDisplayName = string.Empty;
        UserCurrentGroups.Clear();
        AvailableGroups.Clear();
        SelectedGroups.Clear();
    }

    private async Task RemoveUserFromGroup(string groupCode)
    {
        if (string.IsNullOrWhiteSpace(groupCode) || string.IsNullOrWhiteSpace(_groupManagementUserCode))
        {
            await ShowErrorAsyncNotification("Group code and user code are required.");
            return;
        }

        try
        {
            var command = new RemoveUserFromApplicationGroupCommand(_groupManagementUserCode, groupCode);
            var result = await _mediator.SendAsync(command, CancellationToken.None);

            if (result.IsSuccess)
            {
                await ShowSuccessAsyncNotification("User removed from group successfully.");
            await LoadUserGroups(_groupManagementUserCode);
                StateHasChanged();
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to remove user from group.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error removing user {UserCode} from group {GroupCode}", _groupManagementUserCode, groupCode);
            await ShowErrorAsyncNotification("Error removing user from group. Please try again.");
        }
    }

    private async Task AssignUserToGroup(string groupCode)
    {
        if (string.IsNullOrWhiteSpace(groupCode) || string.IsNullOrWhiteSpace(_groupManagementUserCode))
        {
            await ShowErrorAsyncNotification("Group code and user code are required.");
            return;
        }

        try
        {
            var command = new AssignUserToApplicationGroupCommand(_groupManagementUserCode, groupCode);
            var result = await _mediator.SendAsync(command, CancellationToken.None);

            if (result.IsSuccess)
            {
                await ShowSuccessAsyncNotification("User assigned to group successfully.");
            await LoadUserGroups(_groupManagementUserCode);
                StateHasChanged();
            }
            else
            {
                await ShowErrorAsyncNotification(result.Error?.Message ?? "Failed to assign user to group.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error assigning user {UserCode} to group {GroupCode}", _groupManagementUserCode, groupCode);
            await ShowErrorAsyncNotification("Error assigning user to group. Please try again.");
        }
    }

    private async Task AssignMultipleGroups()
    {
        if (string.IsNullOrWhiteSpace(_groupManagementUserCode) || !SelectedGroups.Any(s => s.Value))
        {
            await ShowErrorAsyncNotification("User code and at least one group must be selected.");
            return;
        }

        try
        {
            var selectedGroupCodes = SelectedGroups.Where(s => s.Value).Select(s => s.Key).ToArray();
            int successCount = 0;
            int failureCount = 0;

            foreach (var groupCode in selectedGroupCodes)
            {
                try
                {
                var command = new AssignUserToApplicationGroupCommand(_groupManagementUserCode, groupCode);
                    var result = await _mediator.SendAsync(command, CancellationToken.None);

                    if (result.IsSuccess)
                        successCount++;
                    else
                        failureCount++;
                }
                catch (Exception ex)
                {
                _logger.LogError(ex, "Error assigning user {UserCode} to group {GroupCode}", _groupManagementUserCode, groupCode);
                    failureCount++;
                }
            }

            if (successCount > 0)
            {
                var message = $"Successfully assigned user to {successCount} group(s).";
                if (failureCount > 0)
                    message += $" {failureCount} assignment(s) failed.";
                await ShowSuccessAsyncNotification(message);

            await LoadUserGroups(_groupManagementUserCode);
                StateHasChanged();
            }
            else
            {
                await ShowErrorAsyncNotification("Failed to assign user to groups.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error assigning user {UserCode} to multiple groups", _groupManagementUserCode);
            await ShowErrorAsyncNotification("Error assigning user to groups. Please try again.");
        }
    }

    #endregion

    #region Helper Methods

    
    #endregion
}

