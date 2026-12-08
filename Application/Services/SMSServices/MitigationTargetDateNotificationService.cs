using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using SMS_Application.Common;
using SMS_Domain.Entities;
using SMS_Domain.Enums;
using SMS_Domain.Events;
using SMS_Domain.ValueObjects;

namespace SMS_Application.Services;

public sealed class MitigationTargetDateNotificationService : IMitigationTargetDateNotificationService
{
    private readonly IMitigationService _mitigationService;
    private readonly IBaseEventBus _eventBus;
    private readonly IEventQueueService _eventQueueService;
    private readonly ILogger<MitigationTargetDateNotificationService> _logger;
    private readonly IConfiguration _configuration;

    public MitigationTargetDateNotificationService(
        IMitigationService mitigationService,
        IBaseEventBus eventBus,
        IEventQueueService eventQueueService,
        ILogger<MitigationTargetDateNotificationService> logger,
        IConfiguration configuration)
    {
        _mitigationService = mitigationService ?? throw new ArgumentNullException(nameof(mitigationService));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _eventQueueService = eventQueueService ?? throw new ArgumentNullException(nameof(eventQueueService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    public async Task<Result<int>> ScanAllMitigationsAsync(string triggeredBy, CancellationToken cancellationToken = default)
    {
        var mitigationResult = await _mitigationService.GetAllMitigationsAsync(cancellationToken).ConfigureAwait(false);
        if (mitigationResult.IsFailure || mitigationResult.Value is null)
        {
            _logger.LogApplicationWarning("Mitigation target-date scan failed to load mitigations.");
            return Result.Failure<int>(mitigationResult.Error ?? new Error("MITIGATION_SCAN_LOAD_FAILED", "Failed to load mitigations for target-date scan."));
        }

        var pendingResult = await _eventQueueService.GetQueuedEventsAsync(
            status: QueuedEventStatus.Pending,
            eventType: EventCategory.IntegrationEvent,
            maxResults: 5000).ConfigureAwait(false);

        if (pendingResult.IsFailure)
        {
            _logger.LogApplicationWarning("Mitigation target-date scan failed to load pending queue events.");
            return Result.Failure<int>(pendingResult.Error ?? new Error("MITIGATION_SCAN_QUEUE_LOAD_FAILED", "Failed to load pending queue events."));
        }

        var pendingEvents = pendingResult.Value?.ToList() ?? new List<QueuedEvent>();
        var queuedCount = 0;

        var daysInAdvance = _configuration.GetValue<int?>("NotificationEvents:MitigationTargetDateNotification:Schedule:DaysInAdvance") ?? 14;
        var hoursBefore = _configuration.GetValue<int?>("NotificationEvents:MitigationTargetDateNotification:Schedule:HoursBefore") ?? 24;

        foreach (var mitigation in mitigationResult.Value)
        {
            var mitigationCode = GetMitigationCode(mitigation);
            if (string.IsNullOrWhiteSpace(mitigationCode))
            {
                continue;
            }

            if (mitigation.TargetDate is null || IsMutedStatus(mitigation.Status?.Value))
            {
                await CancelStaleMitigationTargetDatePendingEventsAsync(
                    pendingEvents,
                    mitigationCode,
                    "MitigationTargetDateResync").ConfigureAwait(false);
                continue;
            }

            var timingState = GetMitigationTimingState(mitigation.TargetDate.Value, mitigation.Status?.Value, daysInAdvance, hoursBefore);
            if (timingState == MitigationTimingState.None)
            {
                await CancelStaleMitigationTargetDatePendingEventsAsync(
                    pendingEvents,
                    mitigationCode,
                    "MitigationTargetDateResync").ConfigureAwait(false);
                continue;
            }

            var alertKey = timingState.ToString().ToUpperInvariant();
            var alreadyPending = pendingEvents.Any(qe =>
                IsMitigationTargetDateNotification(qe.EventData, mitigationCode, alertKey));

            if (alreadyPending)
            {
                await CancelStaleMitigationTargetDatePendingEventsAsync(
                    pendingEvents,
                    mitigationCode,
                    "MitigationTargetDateResync",
                    keepAlertKey: alertKey).ConfigureAwait(false);
                continue;
            }

            await CancelStaleMitigationTargetDatePendingEventsAsync(
                pendingEvents,
                mitigationCode,
                "MitigationTargetDateResync").ConfigureAwait(false);

            var recipientEmailResult = ResolveAssignedToRecipient(mitigation);
            if (recipientEmailResult.IsFailure)
            {
                _logger.LogApplicationWarning(
                    "Mitigation target-date notification skipped for mitigation {MitigationCode} because AssignedTo is missing or invalid.",
                    mitigationCode);
                continue;
            }

            var emailEvent = BuildEmailEvent(mitigation, mitigation.HazardCode ?? string.Empty, recipientEmailResult.Value, timingState, daysInAdvance, hoursBefore);
            var publishResult = await _eventBus.PublishIntegrationEventAsync(emailEvent, EventExecutionMode.Manual, cancellationToken).ConfigureAwait(false);
            if (publishResult.IsSuccess)
            {
                queuedCount++;
                pendingEvents.Add(QueuedEvent.FromIntegrationEvent(emailEvent, triggeredBy));
            }
        }

        return Result.Success(queuedCount);
    }

    private async Task CancelStaleMitigationTargetDatePendingEventsAsync(
        List<QueuedEvent> pendingEvents,
        string mitigationCode,
        string cancelledBy,
        string? keepAlertKey = null)
    {
        if (string.IsNullOrWhiteSpace(mitigationCode))
        {
            return;
        }

        var stalePendingAlerts = pendingEvents
            .Where(qe => IsMitigationTargetDateNotificationAnyTiming(qe.EventData, mitigationCode))
            .Where(qe => string.IsNullOrWhiteSpace(keepAlertKey)
                || !IsMitigationTargetDateNotification(qe.EventData, mitigationCode, keepAlertKey))
            .ToList();

        foreach (var pendingAlert in stalePendingAlerts)
        {
            var cancelResult = await _eventQueueService.CancelQueuedEventAsync(
                pendingAlert.QueueCode,
                cancelledBy).ConfigureAwait(false);

            if (cancelResult.IsSuccess)
            {
                pendingEvents.RemoveAll(qe => string.Equals(qe.QueueCode, pendingAlert.QueueCode, StringComparison.OrdinalIgnoreCase));
                continue;
            }

            _logger.LogApplicationWarning(
                "Failed to cancel stale mitigation target-date queue event {QueueCode} for mitigation {MitigationCode}.",
                pendingAlert.QueueCode,
                mitigationCode);
        }
    }

    public async Task<Result> ProcessMitigationUpdateAsync(Mitigation mitigation, string reportId, CancellationToken cancellationToken = default)
    {
        var mitigationCode = GetMitigationCode(mitigation);
        if (string.IsNullOrWhiteSpace(mitigationCode))
        {
            return Result.Success();
        }

        var cancelResult = await CancelPendingMitigationTargetDateNotificationsAsync(mitigationCode, cancellationToken).ConfigureAwait(false);
        if (cancelResult.IsFailure)
        {
            return cancelResult;
        }

        var isCompleted = mitigation.Progress >= 100 || IsMutedStatus(mitigation.Status?.Value);
        if (isCompleted || mitigation.TargetDate is null)
        {
            return Result.Success();
        }

        var recipientEmailResult = ResolveAssignedToRecipient(mitigation);
        if (recipientEmailResult.IsFailure)
        {
            _logger.LogApplicationWarning(
                "Mitigation target-date notification cannot be queued for mitigation {MitigationCode} because AssignedTo is missing or invalid.",
                mitigationCode);
            return Result.Failure(recipientEmailResult.Error!);
        }

        var daysInAdvance = _configuration.GetValue<int?>("NotificationEvents:MitigationTargetDateNotification:Schedule:DaysInAdvance") ?? 14;
        var hoursBefore = _configuration.GetValue<int?>("NotificationEvents:MitigationTargetDateNotification:Schedule:HoursBefore") ?? 24;

        var timingState = GetMitigationTimingState(mitigation.TargetDate.Value, mitigation.Status?.Value, daysInAdvance, hoursBefore);
        if (timingState == MitigationTimingState.None)
        {
            return Result.Success();
        }

        var alertKey = timingState.ToString().ToUpperInvariant();
        var pendingEventsResult = await _eventQueueService.GetQueuedEventsAsync(
            status: QueuedEventStatus.Pending,
            eventType: EventCategory.IntegrationEvent,
            maxResults: 5000).ConfigureAwait(false);

        if (pendingEventsResult.IsFailure)
        {
            return Result.Failure(pendingEventsResult.Error ?? new Error("MITIGATION_PENDING_LOAD_FAILED", "Failed to load pending mitigation notifications."));
        }

        var alreadyPending = (pendingEventsResult.Value ?? [])
            .Any(qe => IsMitigationTargetDateNotification(qe.EventData, mitigationCode, alertKey));

        if (alreadyPending)
        {
            return Result.Success();
        }

        var emailEvent = BuildEmailEvent(mitigation, reportId, recipientEmailResult.Value, timingState, daysInAdvance, hoursBefore);
        var publishResult = await _eventBus.PublishIntegrationEventAsync(emailEvent, EventExecutionMode.Manual, cancellationToken).ConfigureAwait(false);
        return publishResult;
    }

    private async Task<Result> CancelPendingMitigationTargetDateNotificationsAsync(string mitigationCode, CancellationToken cancellationToken)
    {
        var pendingEventsResult = await _eventQueueService.GetQueuedEventsAsync(
            status: QueuedEventStatus.Pending,
            eventType: EventCategory.IntegrationEvent,
            maxResults: 5000).ConfigureAwait(false);

        if (pendingEventsResult.IsFailure || pendingEventsResult.Value is null)
        {
            return pendingEventsResult.IsFailure
                ? Result.Failure(pendingEventsResult.Error)
                : Result.Success();
        }

        var pendingMitigationAlerts = pendingEventsResult.Value
            .Where(qe => IsMitigationTargetDateNotificationAnyTiming(qe.EventData, mitigationCode))
            .ToList();

        foreach (var pendingAlert in pendingMitigationAlerts)
        {
            var cancelResult = await _eventQueueService.CancelQueuedEventAsync(
                pendingAlert.QueueCode,
                "MitigationUpdate").ConfigureAwait(false);

            if (cancelResult.IsFailure)
            {
                _logger.LogApplicationWarning("Failed to cancel pending mitigation target-date notification {QueueCode}.", pendingAlert.QueueCode);
            }
        }

        return Result.Success();
    }

    private static string GetMitigationCode(Mitigation mitigation)
        => (mitigation.Code ?? mitigation.Id.Value ?? string.Empty).Trim();

    private static Result<string> ResolveAssignedToRecipient(Mitigation mitigation)
    {
        var recipientRaw = mitigation.AssignedTo?.Trim();
        if (string.IsNullOrWhiteSpace(recipientRaw))
        {
            return Result.Failure<string>(DomainErrors.MitigationError.AssignedToRequired);
        }

        var recipientEmailResult = Email.Create(recipientRaw);
        if (recipientEmailResult.IsFailure)
        {
            return Result.Failure<string>(DomainErrors.MitigationError.AssignedToInvalidEmail);
        }

        return Result.Success(recipientEmailResult.Value.Value);
    }

    private static bool IsMutedStatus(string? statusValue)
        => string.Equals(statusValue, MitigationStatus.MitigationImplemented.Value, StringComparison.OrdinalIgnoreCase)
            || string.Equals(statusValue, MitigationStatus.HazardEliminated.Value, StringComparison.OrdinalIgnoreCase);

    private static MitigationTimingState GetMitigationTimingState(DateTime targetDate, string? statusValue, int daysInAdvance, int hoursBefore)
    {
        if (IsMutedStatus(statusValue))
        {
            return MitigationTimingState.None;
        }

        var now = DateTime.Now;
        var timeUntilTarget = targetDate - now;

        if (timeUntilTarget.TotalHours < 0)
        {
            return MitigationTimingState.Overdue;
        }

        if (timeUntilTarget.TotalHours <= hoursBefore)
        {
            return MitigationTimingState.DueInFinalWindow;
        }

        if (timeUntilTarget.TotalDays <= daysInAdvance)
        {
            return MitigationTimingState.DueInAdvanceWindow;
        }

        return MitigationTimingState.None;
    }

    private static bool IsMitigationTargetDateNotification(string? eventData, string mitigationCode, string alertKey)
        => !string.IsNullOrWhiteSpace(eventData)
            && eventData.Contains("MitigationTargetDateNotification", StringComparison.OrdinalIgnoreCase)
            && eventData.Contains(mitigationCode, StringComparison.OrdinalIgnoreCase)
            && eventData.Contains(alertKey, StringComparison.OrdinalIgnoreCase);

    private static bool IsMitigationTargetDateNotificationAnyTiming(string? eventData, string mitigationCode)
        => !string.IsNullOrWhiteSpace(eventData)
            && eventData.Contains("MitigationTargetDateNotification", StringComparison.OrdinalIgnoreCase)
            && eventData.Contains(mitigationCode, StringComparison.OrdinalIgnoreCase);

    private static string BuildMitigationTargetDateAlertSubject(string mitigationCode, MitigationTimingState timingState)
    {
        var title = "Mitigation Target Date Alert";
        if (timingState == MitigationTimingState.DueInAdvanceWindow)
        {
            title = "Mitigation 14 Day Target Date Alert";
        }
        else if (timingState == MitigationTimingState.DueInFinalWindow)
        {
            title = "Mitigation 24 Hour Target Date Alert";
        }
        else if (timingState == MitigationTimingState.Overdue)
        {
            title = "Mitigation Past Target Date Alert";
        }

        return $"{title} - {mitigationCode}";
    }

    private static string BuildMitigationTargetDateNotificationEmailHtml(Mitigation mitigation, MitigationTimingState timingState, int daysInAdvance, int hoursBefore)
    {
        var targetDate = mitigation.TargetDate?.ToString("MMMM dd, yyyy h:mm tt") ?? "Not set";
        var alertText = "Mitigation target-date alert.";
        if (timingState == MitigationTimingState.DueInAdvanceWindow)
        {
            alertText = $"This mitigation reaches its target date in approximately {daysInAdvance} days.";
        }
        else if (timingState == MitigationTimingState.DueInFinalWindow)
        {
            alertText = $"This mitigation reaches its target date in approximately {hoursBefore} hours.";
        }
        else if (timingState == MitigationTimingState.Overdue)
        {
            alertText = "This mitigation is now overdue and requires immediate attention.";
        }

        return SMSEmailTemplateBuilder.BuildStandardEmail(
            title: "Mitigation Target Date Notification",
            introHtml: alertText,
            summaryFields:
            [
                new SMSEmailField { Label = "Mitigation ID", Value = mitigation.Code },
                new SMSEmailField { Label = "Hazard ID", Value = mitigation.HazardCode ?? string.Empty },
                new SMSEmailField { Label = "Target Date", Value = targetDate },
                new SMSEmailField { Label = "Current Status", Value = mitigation.Status?.Name ?? mitigation.Status?.Value ?? string.Empty }
            ],
            sections:
            [
                new SMSEmailSection
                {
                    Title = "Mitigation Details",
                    Fields =
                    [
                        new SMSEmailField { Label = "Name", Value = mitigation.Name ?? string.Empty },
                        new SMSEmailField { Label = "Assigned To", Value = mitigation.AssignedTo ?? string.Empty },
                        new SMSEmailField { Label = "Progress", Value = $"{mitigation.Progress}%" },
                        new SMSEmailField { Label = "Description", Value = mitigation.Description ?? string.Empty, IsFullWidth = true }
                    ]
                }
            ],
            footerHtml: "This notification was generated by SMS3 mitigation target-date monitoring.");
    }

    private static EmailNotificationEvent BuildEmailEvent(
        Mitigation mitigation,
        string reportId,
        string recipientEmail,
        MitigationTimingState timingState,
        int daysInAdvance,
        int hoursBefore)
    {
        var mitigationCode = GetMitigationCode(mitigation);
        var alertKey = timingState.ToString().ToUpperInvariant();

        return new EmailNotificationEvent(
            toRecipients: new List<string> { recipientEmail },
            subject: BuildMitigationTargetDateAlertSubject(mitigationCode, timingState),
            body: BuildMitigationTargetDateNotificationEmailHtml(mitigation, timingState, daysInAdvance, hoursBefore),
            isHtmlContent: true,
            reportId: reportId,
            workflowType: "MitigationTargetDateNotification",
            relatedEntityType: "Mitigation",
            relatedEntityId: mitigationCode,
            emailMetadata: new Dictionary<string, object>
            {
                { "AllowDirectToRecipients", true },
                { "MitigationCode", mitigationCode },
                { "AssignedTo", recipientEmail },
                { "HazardCode", mitigation.HazardCode ?? string.Empty },
                { "TargetDate", mitigation.TargetDate?.ToString("O") ?? string.Empty },
                { "TimingAlert", alertKey }
            });
    }

}

