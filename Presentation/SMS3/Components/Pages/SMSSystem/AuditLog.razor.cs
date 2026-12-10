using Microsoft.AspNetCore.Components;
using Radzen;
using Radzen.Blazor;
using SMS_Application.Commands;
using SMS_Application.Interfaces;
using SMS_Application.Queries;
using SMS_Domain.Entities;
using SMS3.Components.Shared;
using SMS3.Components.Shared.UIHelpers;

namespace SMS3.Components.Pages.SMSSystem;

public partial class AuditLog
{
    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;
    [Inject] private DialogService _dialogService { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;

    private RadzenDataGrid<AuditLogEntry>? _grid;
    private List<AuditLogEntry> _entries = new();
    private bool _isLoading = true;
    private string _errorMessage = string.Empty;

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _isLoading = true;
        _errorMessage = string.Empty;

        try
        {
            var result = await _mediator.SendAsync(new GetAllAuditLogEntriesQuery(), CancellationToken.None);
            if (result.IsSuccess)
            {
                _entries = result.Value?.ToList() ?? new List<AuditLogEntry>();
            }
            else
            {
                _entries.Clear();
                _errorMessage = result.Error?.Message ?? "Unable to load the system audit log.";
            }
        }
        catch (Exception ex)
        {
            _entries.Clear();
            _errorMessage = $"Unable to load the system audit log: {ex.Message}";
        }
        finally
        {
            _isLoading = false;
        }
    }

    private async Task PurgeAsync()
    {
        if (!_currentUserService.CanDelete("SMS_System") || !_entries.Any())
        {
            return;
        }

        var confirmed = await _dialogService.Confirm(
            "This will permanently delete every system audit record. This action cannot be undone.",
            "Purge System Audit Log",
            new ConfirmOptions { OkButtonText = "Purge", CancelButtonText = "Cancel" });

        if (confirmed != true)
        {
            return;
        }

        _isLoading = true;
        try
        {
            var result = await _mediator.SendAsync(
                new PurgeAuditLogEntriesCommand(_currentUserService.UserCode),
                CancellationToken.None);

            if (result.IsSuccess)
            {
                _entries.Clear();
                await _notificationHelper.ShowSuccessAsync("The system audit log was purged.");
                if (_grid is not null)
                {
                    await _grid.Reload();
                }
            }
            else
            {
                await _notificationHelper.ShowErrorAsync(result.Error?.Message ?? "Unable to purge the system audit log.");
            }
        }
        catch (Exception ex)
        {
            await _notificationHelper.ShowErrorAsync($"Unable to purge the system audit log: {ex.Message}");
        }
        finally
        {
            _isLoading = false;
        }
    }
}
