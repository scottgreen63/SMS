using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using SMS_Application.Common;
using SMS_Application.Queries;
using SMS_Domain.Common;
using SMS_Domain.Entities;
using SMS_Domain.Enums;
using SMS_Domain.Events;
using SMS_Domain.ValueObjects;

namespace SMS_Application.Services;

public sealed class NotificationsScanService : INotificationsScanService
{
    private readonly IMitigationService _mitigationService;
    private readonly IBaseMediator _mediator;
    private readonly IBaseEventBus _eventBus;
    private readonly IEventQueueService _eventQueueService;
    private readonly ILogger<NotificationsScanService> _logger;
    private readonly IConfiguration _configuration;

    public NotificationsScanService(
        IMitigationService mitigationService,
        IBaseMediator mediator,
        IBaseEventBus eventBus,
        IEventQueueService eventQueueService,
        ILogger<NotificationsScanService> logger,
        IConfiguration configuration)
    {
        _mitigationService = mitigationService ?? throw new ArgumentNullException(nameof(mitigationService));
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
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
        var mitigationHistoryResult = await _eventQueueService.GetQueuedEventsAsync(
            status: null,
            eventType: EventCategory.IntegrationEvent,
            maxResults: 5000).ConfigureAwait(false);

        if (mitigationHistoryResult.IsFailure)
        {
            _logger.LogApplicationWarning("Mitigation target-date scan failed to load queue history for throttling.");
            return Result.Failure<int>(mitigationHistoryResult.Error ?? new Error("MITIGATION_SCAN_HISTORY_LOAD_FAILED", "Failed to load mitigation notification history for throttling."));
        }

        var mitigationHistory = mitigationHistoryResult.Value?.ToList() ?? new List<QueuedEvent>();
        var mitigationThrottleWindow = ResolveMitigationNotificationThrottleWindow();
        var now = DateTime.Now;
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

            if (mitigation.TargetDate is null || IsMutedMitigationStatus(mitigation.Status?.Value))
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

            if (HasRecentMitigationTargetDateNotificationWithinThrottleWindow(mitigationHistory, mitigationCode, now, mitigationThrottleWindow))
            {
                _logger.LogApplicationInformation(
                    "Skipped mitigation target-date notification for mitigation {MitigationCode} because a notification exists within the configured {ThrottleHours}-hour throttle window.",
                    mitigationCode,
                    mitigationThrottleWindow.TotalHours);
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

            var emailEvent = BuildMitigationEmailEvent(mitigation, mitigation.HazardCode ?? string.Empty, recipientEmailResult.Value, timingState, daysInAdvance, hoursBefore);
            var publishResult = await _eventBus.PublishIntegrationEventAsync(emailEvent, EventExecutionMode.Manual, cancellationToken).ConfigureAwait(false);
            if (publishResult.IsSuccess)
            {
                queuedCount++;
                var queuedEvent = QueuedEvent.FromIntegrationEvent(emailEvent, triggeredBy);
                pendingEvents.Add(queuedEvent);
                mitigationHistory.Add(queuedEvent);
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

    public async Task<Result<int>> CancelPendingReportStatusEscalationsAsync(string reportCode, string cancelledBy, CancellationToken cancellationToken = default)
    {
        var normalizedReportCode = reportCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedReportCode))
        {
            return Result.Success(0);
        }

        var pendingEventsResult = await _eventQueueService.GetQueuedEventsAsync(
            status: QueuedEventStatus.Pending,
            eventType: EventCategory.IntegrationEvent,
            maxResults: 5000).ConfigureAwait(false);

        if (pendingEventsResult.IsFailure || pendingEventsResult.Value is null)
        {
            return pendingEventsResult.IsFailure
                ? Result.Failure<int>(pendingEventsResult.Error ?? new Error("REPORT_STATUS_ESCALATION_PENDING_LOAD_FAILED", "Failed to load pending report status escalation notifications."))
                : Result.Success(0);
        }

        var pendingEscalations = pendingEventsResult.Value
            .Where(qe => IsPendingReportStatusEscalation(qe, normalizedReportCode))
            .ToList();

        if (pendingEscalations.Count == 0)
        {
            return Result.Success(0);
        }

        var cancelledCount = 0;
        var cancelledByValue = string.IsNullOrWhiteSpace(cancelledBy) ? "ReportStatusTransition" : cancelledBy.Trim();

        foreach (var pendingEscalation in pendingEscalations)
        {
            var cancelResult = await _eventQueueService.CancelQueuedEventAsync(
                pendingEscalation.QueueCode,
                cancelledByValue).ConfigureAwait(false);

            if (cancelResult.IsSuccess)
            {
                cancelledCount++;
            }
            else
            {
                _logger.LogApplicationWarning("Failed to cancel pending report status escalation notification {QueueCode} for report {ReportCode}.",
                    pendingEscalation.QueueCode,
                    normalizedReportCode);
            }
        }

        return Result.Success(cancelledCount);
    }

    public async Task<Result<int>> CancelPendingNotificationsForReportAsync(string reportCode, string cancelledBy, CancellationToken cancellationToken = default)
    {
        var normalizedReportCode = reportCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedReportCode))
        {
            return Result.Success(0);
        }

        var pendingEventsResult = await _eventQueueService.GetQueuedEventsAsync(
            status: QueuedEventStatus.Pending,
            eventType: EventCategory.IntegrationEvent,
            maxResults: 5000).ConfigureAwait(false);

        if (pendingEventsResult.IsFailure || pendingEventsResult.Value is null)
        {
            return pendingEventsResult.IsFailure
                ? Result.Failure<int>(pendingEventsResult.Error ?? new Error("REPORT_NOTIFICATION_PENDING_LOAD_FAILED", "Failed to load pending report notifications."))
                : Result.Success(0);
        }

        var pendingReportNotifications = pendingEventsResult.Value
            .Where(qe => IsPendingReportNotification(qe, normalizedReportCode))
            .ToList();

        if (pendingReportNotifications.Count == 0)
        {
            return Result.Success(0);
        }

        var cancelledCount = 0;
        var cancelledByValue = string.IsNullOrWhiteSpace(cancelledBy) ? "ReportClosed" : cancelledBy.Trim();

        foreach (var pendingNotification in pendingReportNotifications)
        {
            var cancelResult = await _eventQueueService.CancelQueuedEventAsync(
                pendingNotification.QueueCode,
                cancelledByValue).ConfigureAwait(false);

            if (cancelResult.IsSuccess)
            {
                cancelledCount++;
            }
            else
            {
                _logger.LogApplicationWarning("Failed to cancel pending report notification {QueueCode} for report {ReportCode}.",
                    pendingNotification.QueueCode,
                    normalizedReportCode);
            }
        }

        return Result.Success(cancelledCount);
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

        var isCompleted = mitigation.Progress >= 100 || IsMutedMitigationStatus(mitigation.Status?.Value);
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

        var mitigationHistoryResult = await _eventQueueService.GetQueuedEventsAsync(
            status: null,
            eventType: EventCategory.IntegrationEvent,
            maxResults: 5000).ConfigureAwait(false);

        if (mitigationHistoryResult.IsFailure)
        {
            return Result.Failure(mitigationHistoryResult.Error ?? new Error("MITIGATION_HISTORY_LOAD_FAILED", "Failed to load mitigation notification history for throttling."));
        }

        var mitigationThrottleWindow = ResolveMitigationNotificationThrottleWindow();
        var mitigationHistory = mitigationHistoryResult.Value ?? [];
        if (HasRecentMitigationTargetDateNotificationWithinThrottleWindow(mitigationHistory, mitigationCode, DateTime.Now, mitigationThrottleWindow))
        {
            _logger.LogApplicationInformation(
                "Skipped mitigation update notification for mitigation {MitigationCode} because a notification exists within the configured {ThrottleHours}-hour throttle window.",
                mitigationCode,
                mitigationThrottleWindow.TotalHours);
            return Result.Success();
        }

        var emailEvent = BuildMitigationEmailEvent(mitigation, reportId, recipientEmailResult.Value, timingState, daysInAdvance, hoursBefore);
        return await _eventBus.PublishIntegrationEventAsync(emailEvent, EventExecutionMode.Manual, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<int>> ScanReportsNeedingStatusEscalationAsync(string triggeredBy, CancellationToken cancellationToken = default)
    {
        var enabled = _configuration.GetValue<bool?>("NotificationEvents:HazardReportInactionNotifications:Enabled") ?? true;
        if (!enabled)
        {
            _logger.LogApplicationInformation("Report status escalation scan skipped because feature is disabled.");
            return Result.Success(0);
        }

        var recipientGroups = GetReportRecipientGroups();
        if (!recipientGroups.Any())
        {
            _logger.LogApplicationInformation("Report status escalation scan skipped because no recipient groups are configured.");
            return Result.Success(0);
        }

        var reportsResult = await _mediator.SendAsync(new GetAllReportsQuery(), cancellationToken).ConfigureAwait(false);
        if (reportsResult.IsFailure || reportsResult.Value is null)
        {
            return Result.Failure<int>(reportsResult.Error ?? new Error("REPORT_STATUS_ESCALATION_LOAD_FAILED", "Failed to load reports for escalation scan."));
        }

        var pendingEventsResult = await _eventQueueService.GetQueuedEventsAsync(
            status: QueuedEventStatus.Pending,
            eventType: EventCategory.IntegrationEvent,
            maxResults: 5000).ConfigureAwait(false);

        if (pendingEventsResult.IsFailure)
        {
            return Result.Failure<int>(pendingEventsResult.Error ?? new Error("REPORT_STATUS_ESCALATION_QUEUE_LOAD_FAILED", "Failed to load pending queue events."));
        }

        var pendingEvents = pendingEventsResult.Value?.ToList() ?? new List<QueuedEvent>();
        var escalationHistoryResult = await _eventQueueService.GetQueuedEventsAsync(
            status: null,
            eventType: EventCategory.IntegrationEvent,
            maxResults: 5000).ConfigureAwait(false);

        if (escalationHistoryResult.IsFailure)
        {
            return Result.Failure<int>(escalationHistoryResult.Error ?? new Error("REPORT_STATUS_ESCALATION_HISTORY_LOAD_FAILED", "Failed to load report status escalation history for throttling."));
        }

        var escalationHistory = escalationHistoryResult.Value?.ToList() ?? new List<QueuedEvent>();
        var thresholdHours = ResolveReportStatusEscalationThresholdHours();
        var throttleHours = ResolveReportStatusEscalationThrottleHours();

        var throttleWindow = TimeSpan.FromHours(throttleHours);

        var executionMode = ResolveReportExecutionMode();
        var nowLocal = DateTime.Now;
        var queuedCount = 0;

        _logger.LogApplicationInformation(
            "Report status escalation scan using threshold {ThresholdHours} hour(s), throttle {ThrottleHours} hour(s), execution mode {ExecutionMode}.",
            thresholdHours,
            throttleHours,
            executionMode);

        foreach (var report in reportsResult.Value)
        {
            if (!IsNeedsValidation(report?.Status) || string.IsNullOrWhiteSpace(report?.Code))
            {
                continue;
            }

            var createdLocal = report.CreatedDate ?? report.SubmittedDate;
            var dueLocal = createdLocal.AddHours(thresholdHours);
            if (dueLocal > nowLocal)
            {
                continue;
            }

            var reportCode = report.Code.Trim();

            var pendingEscalationsForReport = pendingEvents
                .Where(qe => IsPendingReportStatusEscalation(qe, reportCode))
                .OrderBy(qe => qe.QueuedAt)
                .ToList();

            if (pendingEscalationsForReport.Count > 0)
            {
                if (pendingEscalationsForReport.Count > 1)
                {
                    foreach (var duplicateEscalation in pendingEscalationsForReport.Skip(1))
                    {
                        var cancelDuplicateResult = await _eventQueueService
                            .CancelQueuedEventAsync(duplicateEscalation.QueueCode, "ReportStatusEscalationDedupe")
                            .ConfigureAwait(false);

                        if (cancelDuplicateResult.IsSuccess)
                        {
                            pendingEvents.RemoveAll(q => string.Equals(q.QueueCode, duplicateEscalation.QueueCode, StringComparison.OrdinalIgnoreCase));
                            _logger.LogApplicationInformation(
                                "Cancelled duplicate pending report status escalation notification {QueueCode} for report {ReportCode}.",
                                duplicateEscalation.QueueCode,
                                reportCode);
                        }
                        else
                        {
                            _logger.LogApplicationWarning(
                                "Failed to cancel duplicate pending report status escalation notification {QueueCode} for report {ReportCode}.",
                                duplicateEscalation.QueueCode,
                                reportCode);
                        }
                    }
                }

                continue;
            }

            if (HasRecentReportStatusEscalationWithinThrottleWindow(escalationHistory, reportCode, nowLocal, throttleWindow))
            {
                _logger.LogApplicationInformation(
                    "Skipped report status escalation notification for report {ReportCode} because a notification exists within the configured {ThrottleHours}-hour throttle window.",
                    reportCode,
                    throttleHours);
                continue;
            }

            var hazardResult = await _mediator.SendAsync(
                new GetHazardsByReportCodeQuery(new ReportID(reportCode)),
                cancellationToken).ConfigureAwait(false);

            var primaryHazard = hazardResult.IsSuccess && hazardResult.Value is not null
                ? hazardResult.Value.FirstOrDefault(h => h.IsInitialHazard) ?? hazardResult.Value.FirstOrDefault()
                : null;

            var escalationEvent = BuildReportEscalationEmailEvent(
                report,
                primaryHazard,
                recipientGroups,
                thresholdHours,
                dueLocal);

            var publishResult = await _eventBus.PublishIntegrationEventAsync(escalationEvent, executionMode, cancellationToken).ConfigureAwait(false);
            if (!publishResult.IsSuccess)
            {
                _logger.LogApplicationWarning("Failed publishing report status escalation notification for report {ReportCode}: {Error}", reportCode, publishResult.Error?.Message);
                continue;
            }

            pendingEvents.Add(QueuedEvent.FromIntegrationEvent(escalationEvent, triggeredBy));
            escalationHistory.Add(QueuedEvent.FromIntegrationEvent(escalationEvent, triggeredBy));
            queuedCount++;
        }

        return Result.Success(queuedCount);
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

    private List<string> GetReportRecipientGroups()
    {
        return _configuration
            .GetSection("NotificationEvents:HazardReportInactionNotifications:Recipients:Groups")
            .Get<string[]>()?
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList()
            ?? new List<string>();
    }

    private EventExecutionMode ResolveReportExecutionMode()
    {
        var configured = _configuration.GetValue<string>("NotificationEvents:HazardReportInactionNotifications:Channels:Email:ExecutionMode");
        if (Enum.TryParse<EventExecutionMode>(configured, true, out var parsed))
        {
            return parsed;
        }

        return EventExecutionMode.Manual;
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

    private static bool IsMutedMitigationStatus(string? statusValue)
        => string.Equals(statusValue, MitigationStatus.MitigationImplemented.Value, StringComparison.OrdinalIgnoreCase)
            || string.Equals(statusValue, MitigationStatus.HazardEliminated.Value, StringComparison.OrdinalIgnoreCase);

    private static MitigationTimingState GetMitigationTimingState(DateTime targetDate, string? statusValue, int daysInAdvance, int hoursBefore)
    {
        if (IsMutedMitigationStatus(statusValue))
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

    private TimeSpan ResolveMitigationNotificationThrottleWindow()
    {
        var throttleHours = _configuration.GetValue<int?>("NotificationEvents:MitigationTargetDateNotification:Schedule:MinimumHoursBetweenNotifications") ?? 24;
        if (throttleHours <= 0)
        {
            throttleHours = 24;
        }

        return TimeSpan.FromHours(throttleHours);
    }

    private int ResolveReportStatusEscalationThresholdHours()
    {
        var configuredThreshold = _configuration.GetValue<int?>("NotificationEvents:HazardReportInactionNotifications:Schedule:StatusEscalationThresholdHours");
        if (!configuredThreshold.HasValue)
        {
            _logger.LogApplicationWarning(
                "HazardReportInactionNotifications threshold is missing. Defaulting to 48 hours.");
            return 48;
        }

        if (configuredThreshold.Value < 0)
        {
            _logger.LogApplicationWarning(
                "HazardReportInactionNotifications threshold {ThresholdHours} is invalid. Defaulting to 48 hours.",
                configuredThreshold.Value);
            return 48;
        }

        return configuredThreshold.Value;
    }

    private int ResolveReportStatusEscalationThrottleHours()
    {
        var configuredThrottle = _configuration.GetValue<int?>("NotificationEvents:HazardReportInactionNotifications:Schedule:MinimumHoursBetweenNotifications");
        if (!configuredThrottle.HasValue)
        {
            _logger.LogApplicationWarning(
                "HazardReportInactionNotifications minimum-hours-between-notifications is missing. Defaulting to 24 hours.");
            return 24;
        }

        if (configuredThrottle.Value <= 0)
        {
            _logger.LogApplicationWarning(
                "HazardReportInactionNotifications minimum-hours-between-notifications {ThrottleHours} is invalid. Defaulting to 24 hours.",
                configuredThrottle.Value);
            return 24;
        }

        return configuredThrottle.Value;
    }

    private static bool HasRecentMitigationTargetDateNotificationWithinThrottleWindow(
        IEnumerable<QueuedEvent> mitigationHistory,
        string mitigationCode,
        DateTime now,
        TimeSpan throttleWindow)
    {
        if (mitigationHistory is null
            || string.IsNullOrWhiteSpace(mitigationCode)
            || throttleWindow <= TimeSpan.Zero)
        {
            return false;
        }

        var windowStart = now.Subtract(throttleWindow);

        return mitigationHistory
            .Where(qe => IsMitigationTargetDateNotificationAnyTiming(qe.EventData, mitigationCode))
            .Where(qe => qe.Status == QueuedEventStatus.Pending
                || qe.Status == QueuedEventStatus.Processing
                || qe.Status == QueuedEventStatus.Processed)
            .Select(GetMitigationNotificationEffectiveTimestamp)
            .Any(ts => ts >= windowStart);
    }

    private static DateTime GetMitigationNotificationEffectiveTimestamp(QueuedEvent queuedEvent)
    {
        if (queuedEvent.Status == QueuedEventStatus.Processed && queuedEvent.ProcessedAt.HasValue)
        {
            return queuedEvent.ProcessedAt.Value;
        }

        return queuedEvent.QueuedAt;
    }

    private static bool IsNeedsValidation(string? status)
        => string.Equals(status, ReportStatus.NeedsValidation.Value, StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, ReportStatus.NeedsValidation.Name, StringComparison.OrdinalIgnoreCase);

    private static bool IsPendingReportStatusEscalation(QueuedEvent queuedEvent, string reportCode)
    {
        if (queuedEvent is null)
        {
            return false;
        }

        if (queuedEvent.EventCategory != EventCategory.IntegrationEvent)
        {
            return false;
        }

        return IsPendingReportStatusEscalation(queuedEvent.EventData, reportCode)
            || string.Equals(queuedEvent.ReportId?.Trim(), reportCode, StringComparison.OrdinalIgnoreCase)
                && queuedEvent.EventType.Equals(SMS_Domain.Enums.EventType.EmailNotification.Value, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(queuedEvent.EventData)
                && queuedEvent.EventData.Contains("SMS Hazard Report Inaction", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPendingReportStatusEscalation(string? eventData, string reportCode)
        => !string.IsNullOrWhiteSpace(eventData)
           && eventData.Contains(reportCode, StringComparison.OrdinalIgnoreCase)
            && (eventData.Contains("HazardReportInactionNotifications", StringComparison.OrdinalIgnoreCase)
               || eventData.Contains("SMS Hazard Report Inaction", StringComparison.OrdinalIgnoreCase));

    private static bool HasRecentReportStatusEscalationWithinThrottleWindow(
        IEnumerable<QueuedEvent> escalationHistory,
        string reportCode,
        DateTime now,
        TimeSpan throttleWindow)
    {
        if (escalationHistory is null
            || string.IsNullOrWhiteSpace(reportCode)
            || throttleWindow <= TimeSpan.Zero)
        {
            return false;
        }

        var windowStart = now.Subtract(throttleWindow);

        return escalationHistory
            .Where(qe => IsPendingReportStatusEscalation(qe, reportCode))
            .Where(qe => qe.Status == QueuedEventStatus.Pending
                || qe.Status == QueuedEventStatus.Processing
                || qe.Status == QueuedEventStatus.Processed)
            .Select(GetReportEscalationEffectiveTimestamp)
            .Any(ts => ts >= windowStart);
    }

    private static DateTime GetReportEscalationEffectiveTimestamp(QueuedEvent queuedEvent)
    {
        if (queuedEvent.Status == QueuedEventStatus.Processed && queuedEvent.ProcessedAt.HasValue)
        {
            return queuedEvent.ProcessedAt.Value;
        }

        return queuedEvent.QueuedAt;
    }

    private static bool IsPendingReportNotification(QueuedEvent queuedEvent, string reportCode)
    {
        if (queuedEvent is null)
        {
            return false;
        }

        if (queuedEvent.EventCategory != EventCategory.IntegrationEvent)
        {
            return false;
        }

        var reportId = queuedEvent.ReportId?.Trim() ?? string.Empty;
        if (string.Equals(reportId, reportCode, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(queuedEvent.EventData)
            && queuedEvent.EventData.Contains(reportCode, StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildMitigationAlertSubject(string mitigationCode, MitigationTimingState timingState)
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

    private static EmailNotificationEvent BuildMitigationEmailEvent(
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
            subject: BuildMitigationAlertSubject(mitigationCode, timingState),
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

    private static EmailNotificationEvent BuildReportEscalationEmailEvent(
        Report report,
        Hazard? hazard,
        List<string> recipientGroups,
        int thresholdHours,
        DateTime dueDate)
    {
        var reportCode = report.Code?.Trim() ?? string.Empty;
        var hazardCode = hazard?.Code ?? string.Empty;
        var hazardDescription = hazard?.Description ?? report.Description ?? string.Empty;

        var body = SMSEmailTemplateBuilder.BuildStandardEmail(
            title: "Hazard Report Inaction Notification",
            introHtml: $"Report remains in <strong>{ReportStatus.NeedsValidation.Value}</strong> after {thresholdHours} hour(s).",
            summaryFields:
            [
                new SMSEmailField { Label = "Report ID", Value = reportCode },
                new SMSEmailField { Label = "Hazard ID", Value = hazardCode },
                new SMSEmailField { Label = "Current Status", Value = report.Status ?? string.Empty },
                new SMSEmailField { Label = "Expected Status", Value = ReportStatus.ReadyForProcessing.Value }
            ],
            sections:
            [
                new SMSEmailSection
                {
                    Title = "Status Escalation Details",
                    Fields =
                    [
                        new SMSEmailField { Label = "Report Inaction Threshold", Value = $"{thresholdHours} hour(s)" },
                        new SMSEmailField { Label = "Report Inaction Checkpoint ", Value = dueDate.ToString("yyyy-MM-dd HH:mm:ss") },
                        new SMSEmailField { Label = "Hazard Description", Value = hazardDescription, IsFullWidth = true }
                    ]
                }
            ],
            footerHtml: "This escalation was generated by report status monitoring.");

        return new EmailNotificationEvent(
            toRecipients: recipientGroups,
            subject: $"SMS Hazard Report Inaction Notification - {reportCode} / {hazardCode}",
            body: body,
            isHtmlContent: true,
            reportId: reportCode,
            workflowType: "HazardReportInactionNotifications",
            relatedEntityType: "Report",
            relatedEntityId: reportCode,
            emailMetadata: new Dictionary<string, object>
            {
                { "ReportCode", reportCode },
                { "HazardCode", hazardCode },
                { "ExpectedStatus", ReportStatus.ReadyForProcessing.Value },
                { "CurrentStatus", report.Status ?? string.Empty },
                { "StatusEscalationThresholdHours", thresholdHours },
                { "StatusCheckDue", dueDate.ToString("O") }
            });
    }

}

