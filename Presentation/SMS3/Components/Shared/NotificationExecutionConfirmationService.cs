using SMS_Application.Interfaces;
using SMS_Domain.Enums;

namespace SMS3.Components.Shared;

public interface INotificationExecutionConfirmationService
{
    Task<bool> ConfirmEmailExecutionAsync(string notificationType, string notificationDisplayName);
}

public sealed class NotificationExecutionConfirmationService : INotificationExecutionConfirmationService
{
    private readonly IEmailNotificationExecutionModeResolver _executionModeResolver;
    private readonly DialogService _dialogService;

    public NotificationExecutionConfirmationService(
        IEmailNotificationExecutionModeResolver executionModeResolver,
        DialogService dialogService)
    {
        _executionModeResolver = executionModeResolver ?? throw new ArgumentNullException(nameof(executionModeResolver));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
    }

    public async Task<bool> ConfirmEmailExecutionAsync(string notificationType, string notificationDisplayName)
    {
        if (string.IsNullOrWhiteSpace(notificationType)
            || !_executionModeResolver.IsEnabled(notificationType))
        {
            return true;
        }

        notificationDisplayName = string.IsNullOrWhiteSpace(notificationDisplayName)
            ? notificationType.Trim()
            : notificationDisplayName.Trim();

        var executionMode = _executionModeResolver.ResolveExecutionMode(
            notificationType,
            NotificationExecutionMode.Manual);

        var message = executionMode == NotificationExecutionMode.Immediate
            ? $"This action will send the {notificationDisplayName} email immediately. Do you want to continue?"
            : $"This action will queue the {notificationDisplayName} email in Notification Management for manual execution. Do you want to continue?";

        var result = await _dialogService.Confirm(
            message,
            "Email Notification Confirmation",
            new ConfirmOptions
            {
                OkButtonText = "Continue",
                CancelButtonText = "Cancel"
            });

        return result == true;
    }
}