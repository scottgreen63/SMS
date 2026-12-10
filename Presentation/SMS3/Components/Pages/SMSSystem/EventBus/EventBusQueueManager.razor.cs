//-----------------------------------------------------------------------
// <copyright file="EventBusQueueManager.razor.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: Code-behind for EventBus Queue Manager page.
//                  Provides management and control of queued events for testing and manual execution.
// </copyright>
//-----------------------------------------------------------------------

using SMS_Domain.Events;

using SMS3.Configuration;
using SMS3.Components.Shared.UIHelpers;

using System.Text;

namespace SMS3.Components.Pages.SMSSystem.EventBus;

/// <summary>
/// Code-behind for EventBus Queue Manager page
/// Provides management interface for queued events
/// </summary>
public partial class EventBusQueueManager
{
    #region Private Fields

    private const string FailedSendManualResendNote = "FAILED SEND - READY FOR MANUAL RESEND";

    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;
    [Inject] private IConfiguration _configuration { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;

    private IEnumerable<QueuedEvent> _queuedEvents = new List<QueuedEvent>();
    private QueueStatistics? _statistics;
    private RadzenDataGrid<QueuedEvent>? _eventGrid;

    private bool _isLoading = true;
    private bool _isProcessing = false;
    private bool _showQueueEventDetailsModal;
    private bool _showEventBusDesignMapModal;
    private QueuedEvent? _selectedQueueEvent;
    private readonly Dictionary<string, string> _hazardTitleByReportId = new(StringComparer.OrdinalIgnoreCase);

    private QueuedEventStatus? _statusFilter = QueuedEventStatus.Pending;
    private EventCategory? _eventTypeFilter = EventCategory.IntegrationEvent;

    #endregion
    // Helper to extract ReportId from any event type
    private string GetEventReportIdentifier(QueuedEvent queuedEvent)
    {
        if (!string.IsNullOrWhiteSpace(queuedEvent.ReportId))
        {
            return queuedEvent.ReportId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(queuedEvent.EventData))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(queuedEvent.EventData);
                var root = doc.RootElement;

                foreach (var property in root.EnumerateObject())
                {
                    if (string.Equals(property.Name, "ReportId", StringComparison.OrdinalIgnoreCase)
                        && property.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        return property.Value.GetString()?.Trim() ?? string.Empty;
                    }
                }
            }
            catch
            {
                // Ignore deserialization errors
            }
        }
        return string.Empty;
    }

    protected string GetEventTypeDisplay(QueuedEvent queuedEvent)
    {
        var eventType = queuedEvent.EventType?.Trim() ?? string.Empty;

        if (queuedEvent.EventCategory != EventCategory.IntegrationEvent
            || !string.Equals(eventType, SMS_Domain.Enums.EventType.EmailNotification.Value, StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrWhiteSpace(eventType)
                ? GetEventReportIdentifier(queuedEvent)
                : eventType;
        }

        var reportIdentifier = GetEventReportIdentifier(queuedEvent);
        var emailType = GetEmailTypeFromEventData(queuedEvent.EventData);
        var channelDisplayName = GetEmailChannelDisplayName();

        var suffixParts = new List<string>();

        if (!string.IsNullOrWhiteSpace(reportIdentifier))
        {
            suffixParts.Add(reportIdentifier.Trim());
        }

        if (!string.IsNullOrWhiteSpace(emailType))
        {
            suffixParts.Add(emailType.Trim());

            var mitigationTimingDisplay = GetMitigationTargetDateTimingDisplay(queuedEvent.EventData);
            if (!string.IsNullOrWhiteSpace(mitigationTimingDisplay))
            {
                suffixParts.Add(mitigationTimingDisplay);
            }

            var reportInactionTimingDisplay = GetHazardReportInactionTimingDisplay(queuedEvent.EventData);
            if (!string.IsNullOrWhiteSpace(reportInactionTimingDisplay))
            {
                suffixParts.Add(reportInactionTimingDisplay);
            }
        }

        var queuedBy = queuedEvent.QueuedBy?.Trim() ?? string.Empty;
        if (string.Equals(queuedBy, FailedSendManualResendNote, StringComparison.OrdinalIgnoreCase))
        {
            suffixParts.Add(FailedSendManualResendNote);
        }

        if (suffixParts.Count == 0)
        {
            return channelDisplayName;
        }

        return $"{channelDisplayName} {string.Join(" - ", suffixParts)}";
    }

    private static string GetHazardTitleFromEventData(string eventData)
    {
        if (string.IsNullOrWhiteSpace(eventData))
        {
            return string.Empty;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(eventData);
            var root = doc.RootElement;

            var title = FirstString(root,
                "HazardTitle",
                "hazardTitle",
                "HazardName",
                "hazardName",
                "Name",
                "name");

            return title;
        }
        catch
        {
            return string.Empty;
        }
    }

    private string GetMitigationTargetDateTimingDisplay(string? eventData)
    {
        if (string.IsNullOrWhiteSpace(eventData))
        {
            return string.Empty;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(eventData);
            var root = doc.RootElement;

            var workflowType = FirstString(root, "WorkflowType", "workflowType");
            if (!string.Equals(workflowType, "MitigationTargetDateNotification", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            var timingAlert = GetMitigationTimingAlert(root);
            var daysInAdvance = _configuration.GetValue<int?>("NotificationEvents:MitigationTargetDateNotification:Schedule:DaysInAdvance") ?? 14;
            var hoursBefore = _configuration.GetValue<int?>("NotificationEvents:MitigationTargetDateNotification:Schedule:HoursBefore") ?? 24;
            var relativeTiming = GetMitigationRelativeTimingDisplay(root);

            var windowLabel = string.Empty;

            if (string.Equals(timingAlert, "DUEINADVANCEWINDOW", StringComparison.OrdinalIgnoreCase))
            {
                windowLabel = $"{daysInAdvance} Day Window";
            }
            else if (string.Equals(timingAlert, "DUEINFINALWINDOW", StringComparison.OrdinalIgnoreCase))
            {
                windowLabel = $"{hoursBefore} Hour Window";
            }
            else if (string.Equals(timingAlert, "OVERDUE", StringComparison.OrdinalIgnoreCase))
            {
                windowLabel = "Overdue";
            }

            if (string.IsNullOrWhiteSpace(windowLabel))
            {
                return relativeTiming;
            }

            if (string.IsNullOrWhiteSpace(relativeTiming))
            {
                return windowLabel;
            }

            return $"{windowLabel} ({relativeTiming})";
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string GetMitigationRelativeTimingDisplay(System.Text.Json.JsonElement root)
    {
        var targetDateRaw = GetMitigationTargetDateRaw(root);
        if (string.IsNullOrWhiteSpace(targetDateRaw)
            || !DateTime.TryParse(targetDateRaw, out var targetDate))
        {
            return string.Empty;
        }

        var now = DateTime.Now;
        var delta = targetDate - now;

        if (delta.TotalHours < 0)
        {
            var overdueSpan = now - targetDate;
            if (overdueSpan.TotalHours < 24)
            {
                var overdueHours = Math.Max(1, (int)Math.Ceiling(overdueSpan.TotalHours));
                return $"{FormatCount(overdueHours, "Hour")} Overdue";
            }

            var overdueDays = Math.Max(1, (int)Math.Ceiling(overdueSpan.TotalDays));
            return $"{FormatCount(overdueDays, "Day")} Overdue";
        }

        if (delta.TotalHours <= 24)
        {
            var hoursUntil = Math.Max(1, (int)Math.Ceiling(delta.TotalHours));
            return $"{FormatCount(hoursUntil, "Hour")} Until Target";
        }

        var daysUntil = Math.Max(1, (int)Math.Ceiling(delta.TotalDays));
        return $"{FormatCount(daysUntil, "Day")} Until Target";
    }

    private string GetHazardReportInactionTimingDisplay(string? eventData)
    {
        if (string.IsNullOrWhiteSpace(eventData))
        {
            return string.Empty;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(eventData);
            var root = doc.RootElement;
            var workflowType = FirstString(root, "WorkflowType", "workflowType");
            if (!string.Equals(workflowType, "HazardReportInactionNotifications", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            var thresholdHours = _configuration.GetValue<int?>("NotificationEvents:HazardReportInactionNotifications:Schedule:StatusEscalationThresholdHours") ?? 48;
            if (thresholdHours < 0)
            {
                thresholdHours = 48;
            }
            var thresholdLabel = $"{FormatCount(thresholdHours, "Hour")} Without Action";
            var relativeTiming = GetStatusEscalationRelativeTimingDisplay(root);

            if (string.IsNullOrWhiteSpace(relativeTiming))
            {
                return thresholdLabel;
            }

            return $"{thresholdLabel} ({relativeTiming})";
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string GetStatusEscalationRelativeTimingDisplay(System.Text.Json.JsonElement root)
    {
        var dueRaw = GetStatusEscalationDueRaw(root);
        if (string.IsNullOrWhiteSpace(dueRaw)
            || !DateTimeOffset.TryParse(dueRaw, out var dueAt))
        {
            return string.Empty;
        }

        var dueLocal = dueAt.ToLocalTime();
        var now = DateTimeOffset.Now;

        if (now >= dueLocal)
        {
            return FormatElapsedThresholdTiming(now - dueLocal, "Past Threshold");
        }

        return FormatElapsedThresholdTiming(dueLocal - now, "Until Threshold");
    }

    private static string FormatElapsedThresholdTiming(TimeSpan duration, string suffix)
    {
        if (duration.TotalHours < 24)
        {
            var hours = Math.Max(1, (int)Math.Ceiling(duration.TotalHours));
            return $"{FormatCount(hours, "Hour")} {suffix}";
        }

        var days = Math.Max(1, (int)Math.Floor(duration.TotalDays));
        var remainingHours = Math.Max(0, (int)Math.Ceiling(duration.TotalHours - (days * 24)));

        if (remainingHours == 0)
        {
            return $"{FormatCount(days, "Day")} {suffix}";
        }

        return $"{FormatCount(days, "Day")} {FormatCount(remainingHours, "Hour")} {suffix}";
    }

    private static string GetMitigationTargetDateRaw(System.Text.Json.JsonElement root)
    {
        var targetDate = FirstString(root, "TargetDate", "targetDate");
        if (!string.IsNullOrWhiteSpace(targetDate))
        {
            return targetDate;
        }

        if (TryGetObject(root, "EmailMetadata", out var emailMetadata)
            || TryGetObject(root, "emailMetadata", out emailMetadata))
        {
            targetDate = FirstString(emailMetadata, "TargetDate", "targetDate");
            if (!string.IsNullOrWhiteSpace(targetDate))
            {
                return targetDate;
            }
        }

        return string.Empty;
    }

    private static string GetStatusEscalationDueRaw(System.Text.Json.JsonElement root)
    {
        var statusCheckDue = FirstString(root, "StatusCheckDue", "statusCheckDue");
        if (!string.IsNullOrWhiteSpace(statusCheckDue))
        {
            return statusCheckDue;
        }

        if (TryGetObject(root, "EmailMetadata", out var emailMetadata)
            || TryGetObject(root, "emailMetadata", out emailMetadata))
        {
            statusCheckDue = FirstString(emailMetadata, "StatusCheckDue", "statusCheckDue");
            if (!string.IsNullOrWhiteSpace(statusCheckDue))
            {
                return statusCheckDue;
            }
        }

        return string.Empty;
    }

    private static string FormatCount(int count, string unit)
    {
        return count == 1
            ? $"1 {unit}"
            : $"{count} {unit}s";
    }

    private static string GetMitigationTimingAlert(System.Text.Json.JsonElement root)
    {
        var timingAlert = FirstString(root, "TimingAlert", "timingAlert");
        if (!string.IsNullOrWhiteSpace(timingAlert))
        {
            return timingAlert;
        }

        if (TryGetObject(root, "EmailMetadata", out var emailMetadata)
            || TryGetObject(root, "emailMetadata", out emailMetadata))
        {
            timingAlert = FirstString(emailMetadata, "TimingAlert", "timingAlert");
            if (!string.IsNullOrWhiteSpace(timingAlert))
            {
                return timingAlert;
            }
        }

        var subject = FirstString(root, "Subject", "subject");
        if (subject.Contains("Past Target Date", StringComparison.OrdinalIgnoreCase))
        {
            return "OVERDUE";
        }

        if (subject.Contains("24 Hour", StringComparison.OrdinalIgnoreCase))
        {
            return "DUEINFINALWINDOW";
        }

        if (subject.Contains("14 Day", StringComparison.OrdinalIgnoreCase))
        {
            return "DUEINADVANCEWINDOW";
        }

        return string.Empty;
    }

    private string GetEmailTypeFromEventData(string eventData)
    {
        if (string.IsNullOrWhiteSpace(eventData))
        {
            return string.Empty;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(eventData);
            var root = doc.RootElement;

            if (TryGetObject(root, "EmailMetadata", out var emailMetadata)
                || TryGetObject(root, "emailMetadata", out emailMetadata))
            {
                var smartLabel = FirstString(emailMetadata, "SmartLabel", "smartLabel", "NotificationLabel", "notificationLabel");
                if (!string.IsNullOrWhiteSpace(smartLabel))
                {
                    return smartLabel.Trim();
                }
            }

            var notificationType = FirstString(root, "WorkflowType", "workflowType");
            if (!string.IsNullOrWhiteSpace(notificationType))
            {
                var configuredName = _configuration.GetValue<string>($"NotificationEvents:{notificationType}:Name");
                if (!string.IsNullOrWhiteSpace(configuredName))
                {
                    return configuredName.Trim();
                }
            }

            var subject = FirstString(root, "Subject", "subject");
            if (string.IsNullOrWhiteSpace(subject))
            {
                return string.Empty;
            }

            var label = subject.Trim();
            var colonIndex = label.IndexOf(':');
            if (colonIndex > 0)
            {
                label = label[..colonIndex].Trim();
            }

            return label;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool TryGetObject(System.Text.Json.JsonElement element, string propertyName, out System.Text.Json.JsonElement value)
    {
        value = default;

        if (element.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                value = property.Value;
                return true;
            }
        }

        return false;
    }

    private static bool IsSuppressedEmailDisplayToken(string value)
    {
        return value.Equals(SystemConstants.FlyPdxApiSource, StringComparison.OrdinalIgnoreCase);
    }

    private string GetEmailChannelDisplayName()
    {
        var configuredName = _configuration.GetValue<string>("NotificationEvents:ChannelDisplayNames:Email");
        return string.IsNullOrWhiteSpace(configuredName)
            ? "Email"
            : configuredName.Trim();
    }

    #region Filter Options

    private readonly List<FilterOption<QueuedEventStatus?>> _statusOptions = new()
    {
        new(null, "All Statuses"),
        new(QueuedEventStatus.Pending, "Pending"),
        new(QueuedEventStatus.Processing, "Processing"),
        new(QueuedEventStatus.Processed, "Processed"),
        new(QueuedEventStatus.Failed, "Failed"),
        new(QueuedEventStatus.Cancelled, "Cancelled")
    };

    private readonly List<FilterOption<EventCategory?>> _eventTypeOptions = new()
    {
        new(null, "All Types"),
        new(EventCategory.DomainEvent, "Domain Events"),
        new(EventCategory.IntegrationEvent, "Integration Events"),
        new(EventCategory.UIEvent, "UI Events")
    };

    #endregion

    #region Lifecycle Methods

    protected override async Task OnInitializedAsync()
    {
        try
        {
            await LoadQueuedEvents();
            await LoadStatistics();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize EventBus Queue Manager");
            await _notificationHelper.ShowErrorAsync("Initialization Error: Failed to load queue data. Please refresh the page.", 4000);
        }
        finally
        {
            _isLoading = false;
        }
    }

    #endregion

    #region Data Loading Methods

    private async Task LoadQueuedEvents()
    {
        try
        {
            _isLoading = true;
            StateHasChanged();

            var result = await _mediator.SendAsync(
                new GetQueuedEventsQuery(_statusFilter, _eventTypeFilter, 1000),
                CancellationToken.None);

            if (result.IsSuccess)
            {
                _queuedEvents = result.Value;
                await BuildHazardTitleCacheAsync(_queuedEvents);
                _logger.LogDebug("Loaded {EventCount} queued events", _queuedEvents.Count());
            }
            else
            {
                _logger.LogWarning("Failed to load queued events: {Error}", result.Error.Message);
                await _notificationHelper.ShowWarningAsync($"Load Error: {result.Error.Message}", 4000);
                _queuedEvents = new List<QueuedEvent>();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while loading queued events");
            await _notificationHelper.ShowErrorAsync("Load Error: An unexpected error occurred while loading events.", 4000);
            _queuedEvents = new List<QueuedEvent>();
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }

    private async Task BuildHazardTitleCacheAsync(IEnumerable<QueuedEvent> queuedEvents)
    {
        _hazardTitleByReportId.Clear();

        var reportIds = queuedEvents
            .Where(e => e.EventCategory == EventCategory.IntegrationEvent
                        && string.Equals(e.EventType, SMS_Domain.Enums.EventType.EmailNotification.Value, StringComparison.OrdinalIgnoreCase))
            .Select(GetEventReportIdentifier)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var reportId in reportIds)
        {
            try
            {
                var hazardsResult = await _mediator.SendAsync(new GetHazardsByReportCodeQuery(new ReportID(reportId)), CancellationToken.None);
                if (hazardsResult.IsFailure || hazardsResult.Value == null || hazardsResult.Value.Count == 0)
                {
                    continue;
                }

                var title = hazardsResult.Value
                    .Select(h => string.IsNullOrWhiteSpace(h.HazardTitle) ? h.Name : h.HazardTitle)
                    .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

                if (!string.IsNullOrWhiteSpace(title))
                {
                    _hazardTitleByReportId[reportId] = title.Trim();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Unable to hydrate hazard title for report {ReportId}", reportId);
            }
        }
    }

    private async Task LoadStatistics()
    {
        try
        {
            var result = await _mediator.SendAsync(
                new GetEventQueueStatisticsQuery(),
                CancellationToken.None);

            if (result.IsSuccess)
            {
                _statistics = result.Value;
                _logger.LogDebug("Loaded queue statistics: {Pending} pending, {Processed} processed", 
                    _statistics.PendingCount, _statistics.ProcessedCount);
            }
            else
            {
                _logger.LogWarning("Failed to load queue statistics: {Error}", result.Error.Message);
                _statistics = null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while loading queue statistics");
            _statistics = null;
        }

        StateHasChanged();
    }

    #endregion

    #region Event Handling Methods

    private async Task OnFilterChanged()
    {
        _logger.LogDebug("Filters changed - Status: {Status}, Type: {Type}", _statusFilter, _eventTypeFilter);
        await LoadQueuedEvents();
        await LoadStatistics();
    }

    private async Task OpenEventBusSettingsAsync()
    {
        if (_isProcessing)
        {
            return;
        }

        var result = await _dialogService.OpenAsync<EventBusSettings>(
            "Event Bus Settings",
            null,
            new DialogOptions
            {
                Width = "1280px",
                Height = "760px",
                Resizable = true,
                Draggable = true,
                ShowClose = true
            });

        if (result is bool saved && saved)
        {
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task OpenEventBusDesignMapAsync()
    {
        if (_isProcessing)
        {
            return;
        }

        _showEventBusDesignMapModal = true;
        await InvokeAsync(StateHasChanged);
    }

    private async Task ExecuteQueueEvent(string queueCode)
    {
        try
        {
            _isProcessing = true;
            StateHasChanged();

            _logger.LogInformation("Manually executing queue event {QueueCode}", queueCode);

            // Get the event details before execution
            var eventResult = await _mediator.SendAsync(
                new GetQueuedEventByCodeQuery(queueCode),
                CancellationToken.None);
            if (!eventResult.IsSuccess)
            {
                await _notificationHelper.ShowErrorAsync($"Queue Event Not Found: {eventResult.Error?.Message ?? "Queue event not found."}", 4000);
                return;
            }

            var queuedEvent = eventResult.Value;
            var isPendingEvent = IsStatus(queuedEvent.Status, QueuedEventStatus.Pending);
            var isEmailPreviewEvent = IsEventCategory(queuedEvent.EventCategory, EventCategory.IntegrationEvent)
                && string.Equals(queuedEvent.EventType, SMS_Domain.Enums.EventType.EmailNotification.Value, StringComparison.OrdinalIgnoreCase);

            // Check for IntegrationEvent and Email Notification
            if (isEmailPreviewEvent)
            {
                try
                {
                    if (!TryValidateEmailPayloadForTemplateSelection(queuedEvent.EventData, out var payloadValidationMessage))
                    {
                        _logger.LogWarning("Cannot execute email queue event {QueueCode}: {Reason}", queueCode, payloadValidationMessage);
                        await _notificationHelper.ShowErrorAsync($"Email Queue Event Invalid: {payloadValidationMessage} Rebuild or cancel this queued email event.", 5000);
                        return;
                    }

                    var emailEvent = DeserializeEmailPreviewPayload(queuedEvent.EventData);
                    if (emailEvent == null)
                    {
                        _logger.LogWarning("Cannot execute email queue event {QueueCode}: deserialized email preview payload is null.", queueCode);
                        await _notificationHelper.ShowErrorAsync("Email Queue Event Invalid: Could not load email details for template selection. Rebuild or cancel this queued email event.", 5000);
                        return;
                    }

                    var subject = emailEvent.Subject ?? string.Empty;
                    var body = emailEvent.Body ?? string.Empty;

                    AppendEmailPreviewDetails(queuedEvent, emailEvent, ref subject, ref body);

                    var previewToRecipients = await ResolvePreviewRecipientsAsync(emailEvent.ToRecipients, enforceGroupContactOnly: true);
                    var previewCcRecipients = await ResolvePreviewRecipientsAsync(emailEvent.CcRecipients, enforceGroupContactOnly: false);
                    var previewBccRecipients = await ResolvePreviewRecipientsAsync(emailEvent.BccRecipients, enforceGroupContactOnly: false);

                    var model = new EmailNotification
                    {
                        To = previewToRecipients,
                        Cc = previewCcRecipients,
                        Bcc = previewBccRecipients,
                        Subject = subject,
                        BodyHtml = emailEvent.IsHtmlContent ? ((MarkupString)body).Value : body.Replace("\n", "<br />")
                    };

                    if (previewToRecipients.Count == 0)
                    {
                        var unresolvedToTokens = await GetUnresolvedToRecipientTokensAsync(emailEvent.ToRecipients);
                        if (unresolvedToTokens.Count > 0)
                        {
                            model.HasToValidationError = true;
                            model.ToValidationMessage =
                                $"Approver group ContactEmail is missing or unresolved for: {string.Join(", ", unresolvedToTokens)}. " +
                                "Add ContactEmail to the approver group(s) and rebuild this email event.";
                        }
                    }

                    var templateSelection = await _dialogService.Confirm(
                        "Do you want to use the SMS Integrated Email Template or the Generic Email Template?",
                        "Choose Email Template",
                        new ConfirmOptions
                        {
                            OkButtonText = "SMS Integrated Template",
                            CancelButtonText = "Generic Template"
                        });

                    if (templateSelection is null)
                    {
                        _logger.LogInformation("Email template selection dialog dismissed for queue event {QueueCode}; queue status remains unchanged.", queueCode);
                        return;
                    }

                    var dialogTitle = templateSelection == true
                        ? "SMS Integrated Email Template"
                        : "Generic Email Template";

                    var deferSendToQueueExecution = templateSelection == true && isPendingEvent;

                    var dialogParameters = new Dictionary<string, object?>
                    {
                        { "InitialModel", model },
                        { "DeferSendToQueueExecution", deferSendToQueueExecution },
                        { "DialogTitleOverride", dialogTitle }
                    };

                    var dialogResult = templateSelection == true
                        ? await _dialogService.OpenAsync<Components.IntegratedEmailCompose>(
                            string.Empty,
                            dialogParameters,
                            new DialogOptions { Width = "1050px", Height = "1000px", Resizable = true, Draggable = true, ShowClose = false, ShowTitle = false, CssClass = "sms-email-compose-dialog" })
                        : await _dialogService.OpenAsync<Components.GenericEmailCompose>(
                            string.Empty,
                            dialogParameters,
                            new DialogOptions { Width = "1050px", Height = "1000px", Resizable = true, Draggable = true, ShowClose = false, ShowTitle = false, CssClass = "sms-email-compose-dialog" });

                    var emailSent = dialogResult is bool sent && sent;

                    if (!emailSent)
                    {
                        _logger.LogInformation("Email dialog cancelled for queue event {QueueCode}; queue status remains unchanged.", queueCode);
                        return;
                    }

                    if (!isPendingEvent)
                    {
                        await _notificationHelper.ShowSuccessAsync("Email Re-Sent: Email was sent again without changing the original queue record.", 3000);

                        _logger.LogInformation("Email queue event {QueueCode} re-sent from queue manager for status {Status}", queueCode, queuedEvent.Status);
                        return;
                    }

                    if (templateSelection == false)
                    {
                        var cancelResult = await _mediator.SendAsync(new CancelQueuedEventCommand(queueCode, "ManualUI"), CancellationToken.None);
                        if (cancelResult.IsSuccess)
                        {
                            await _notificationHelper.ShowSuccessAsync("Email Sent: Generic template email sent. Original queued event was cancelled.", 3000);
                            _logger.LogInformation("Generic compose email sent and queued event {QueueCode} cancelled.", queueCode);
                        }
                        else
                        {
                            await _notificationHelper.ShowWarningAsync("Email sent, but the original queued event could not be cancelled automatically.");
                            _logger.LogWarning("Generic compose email sent but failed to cancel queued event {QueueCode}: {Error}", queueCode, cancelResult.Error?.Message ?? "Unknown error");
                        }

                        await LoadQueuedEvents();
                        await LoadStatistics();
                        return;
                    }

                    var executeResult = await _mediator.SendAsync(
                        new ExecuteQueuedEventCommand(queueCode, "ManualUI"),
                        CancellationToken.None);

                    if (executeResult.IsSuccess)
                    {
                        await _notificationHelper.ShowSuccessAsync("Email Sent: The queued email was delivered and the queue event was marked processed.", 4000);
                        _logger.LogInformation("Integrated compose email sent and queued event {QueueCode} processed.", queueCode);
                    }
                    else
                    {
                        await _notificationHelper.ShowErrorAsync($"Email Send Failed: {executeResult.Error?.Message ?? "The queued email could not be delivered."}", 5000);
                        _logger.LogWarning("Integrated compose email failed for queued event {QueueCode}: {Error}", queueCode, executeResult.Error?.Message ?? "Unknown error");
                    }

                    await LoadQueuedEvents();
                    await LoadStatistics();
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Cannot execute email queue event {QueueCode}: invalid email payload prevented template prompt.", queueCode);
                    await _notificationHelper.ShowErrorAsync("Email Queue Event Invalid: Could not load email payload for template selection. Rebuild or cancel this queued email event.", 5000);
                    return;
                }
            }

            // UI Event logic (existing)
            var isUIEvent = queuedEvent.EventCategory == EventCategory.UIEvent;
            var uiEventData = isUIEvent ? DeserializeUIEventData(queuedEvent.EventData) : null;

            var result = await _mediator.SendAsync(new ExecuteQueuedEventCommand(queueCode, "ManualUI"), CancellationToken.None);

            if (result.IsSuccess)
            {
                // Show actual UI notification if this was a UI event
                if (isUIEvent && uiEventData != null)
                {
                    ShowUIEventNotification(uiEventData);
                }

                _logger.LogInformation("Successfully executed queue event {QueueCode}", queueCode);
            }
            else
            {
                // Only show notifications for actual failures
                await _notificationHelper.ShowErrorAsync($"Queue Event Execution Failed: {result.Error.Message}", 4000);

                _logger.LogWarning("Failed to execute queue event {QueueCode}: {Error}", queueCode, result.Error.Message);
            }

            // Refresh the data
            await LoadQueuedEvents();
            await LoadStatistics();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while executing queue event {QueueCode}", queueCode);
            await _notificationHelper.ShowErrorAsync("Queue Event Execution Error: An unexpected error occurred during queue event execution.", 4000);
        }
        finally
        {
            _isProcessing = false;
            StateHasChanged();
        }
    }

    private static void AppendEmailPreviewDetails(QueuedEvent queuedEvent, EmailPreviewPayload emailEvent, ref string subject, ref string body)
    {
        if (string.IsNullOrWhiteSpace(queuedEvent.EventData))
        {
            return;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(queuedEvent.EventData);
            var root = doc.RootElement;

            if (IsHazardEmail(emailEvent))
            {
                var reportCode = FirstString(root, "ReportId", "reportId", "ReportCode", "reportCode");
                var hazardCode = FirstString(root, "RelatedEntityId", "relatedEntityId", "HazardCode", "hazardCode");
                var hazardCategory = FirstString(root, "HazardCategory", "hazardCategory", "Category", "category");
                var hazardType = FirstString(root, "HazardType", "hazardType", "Type", "type");

                if (!string.IsNullOrWhiteSpace(reportCode))
                {
                    subject = EnsureToken(subject, reportCode.Trim());
                }

                if (!string.IsNullOrWhiteSpace(hazardCode))
                {
                    subject = EnsureToken(subject, hazardCode.Trim());
                }

                var details = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(hazardCategory))
                {
                    details.AppendLine($"Hazard Category: {hazardCategory}");
                }

                if (!string.IsNullOrWhiteSpace(hazardType))
                {
                    details.AppendLine($"Hazard Type: {hazardType}");
                }

                if (details.Length > 0)
                {
                    body = AppendTextBlock(body, details.ToString().TrimEnd());
                }
            }
            else if (IsMitigationEmail(emailEvent))
            {
                var mitigationCode = FirstString(root, "RelatedEntityId", "relatedEntityId", "MitigationCode", "mitigationCode");
                var mitigationName = FirstString(root, "MitigationName", "mitigationName", "Name", "name");

                if (!string.IsNullOrWhiteSpace(mitigationCode))
                {
                    subject = EnsureToken(subject, mitigationCode.Trim());
                }

                if (!string.IsNullOrWhiteSpace(mitigationName))
                {
                    body = AppendTextBlock(body, $"Mitigation Name: {mitigationName}");
                }
            }
        }
        catch
        {
            // Leave original preview content unchanged if payload parsing fails.
        }
    }

    private static bool TryValidateEmailPayloadForTemplateSelection(string? eventData, out string validationMessage)
    {
        if (string.IsNullOrWhiteSpace(eventData))
        {
            validationMessage = "Queued email payload is empty.";
            return false;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(eventData);
            var root = doc.RootElement;

            var toRecipientsProperty = root
                .EnumerateObject()
                .FirstOrDefault(property => string.Equals(property.Name, "ToRecipients", StringComparison.OrdinalIgnoreCase));

            if (toRecipientsProperty.Value.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                validationMessage = "Queued email payload is missing ToRecipients.";
                return false;
            }

            var hasEligibleRecipient = toRecipientsProperty.Value
                .EnumerateArray()
                .Any(item => item.ValueKind == System.Text.Json.JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(item.GetString()));

            if (!hasEligibleRecipient)
            {
                validationMessage = "Queued email has no eligible To recipients.";
                return false;
            }

            validationMessage = string.Empty;
            return true;
        }
        catch (System.Text.Json.JsonException)
        {
            validationMessage = "Queued email payload is not valid JSON.";
            return false;
        }
    }

    private static bool IsHazardEmail(EmailPreviewPayload emailEvent)
    {
        return string.Equals(emailEvent.RelatedEntityType, "Hazard", StringComparison.OrdinalIgnoreCase)
               || string.Equals(emailEvent.WorkflowType, "HazardNotification", StringComparison.OrdinalIgnoreCase)
               || (emailEvent.Subject?.Contains("Hazard", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static bool IsMitigationEmail(EmailPreviewPayload emailEvent)
    {
        return string.Equals(emailEvent.RelatedEntityType, "Mitigation", StringComparison.OrdinalIgnoreCase)
               || (emailEvent.WorkflowType?.Contains("Mitigation", StringComparison.OrdinalIgnoreCase) ?? false)
               || (emailEvent.Subject?.Contains("Mitigation", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static EmailPreviewPayload? DeserializeEmailPreviewPayload(string eventData)
    {
        if (string.IsNullOrWhiteSpace(eventData))
        {
            return null;
        }

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<EmailPreviewPayload>(
                eventData,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
        }
        catch
        {
            return null;
        }
    }

    private sealed class EmailPreviewPayload
    {
        public List<string> ToRecipients { get; set; } = new();
        public List<string> CcRecipients { get; set; } = new();
        public List<string> BccRecipients { get; set; } = new();
        public string Subject { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public bool IsHtmlContent { get; set; }
        public string? RelatedEntityType { get; set; }
        public string? WorkflowType { get; set; }
    }

    private static string FirstString(System.Text.Json.JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (TryGetStringValue(root, name, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return string.Empty;
    }

    private static bool TryGetStringValue(System.Text.Json.JsonElement element, string propertyName, out string value)
    {
        value = string.Empty;

        if (element.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                if (property.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    value = property.Value.GetString() ?? string.Empty;
                    return true;
                }

                if (property.Value.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    if (TryGetStringValue(property.Value, "Value", out var nested))
                    {
                        value = nested;
                        return true;
                    }

                    if (TryGetStringValue(property.Value, "Name", out nested))
                    {
                        value = nested;
                        return true;
                    }
                }

                return false;
            }

            if (property.Value.ValueKind == System.Text.Json.JsonValueKind.Object
                && TryGetStringValue(property.Value, propertyName, out value))
            {
                return true;
            }
        }

        return false;
    }

    private static string EnsureToken(string subject, string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return subject;
        }

        if (subject.Contains(token, StringComparison.OrdinalIgnoreCase))
        {
            return subject;
        }

        return string.IsNullOrWhiteSpace(subject)
            ? token
            : $"{subject} - {token}";
    }

    private static string AppendTextBlock(string existingBody, string details)
    {
        if (string.IsNullOrWhiteSpace(details))
        {
            return existingBody;
        }

        if (string.IsNullOrWhiteSpace(existingBody))
        {
            return details;
        }

        if (existingBody.Contains(details, StringComparison.OrdinalIgnoreCase))
        {
            return existingBody;
        }

        return $"{existingBody}\n\n{details}";
    }

    private async Task<List<string>> ResolvePreviewRecipientsAsync(IEnumerable<string>? recipients, bool enforceGroupContactOnly)
    {
        if (recipients is null)
        {
            return new List<string>();
        }

        var resolved = new List<string>();
        var unresolved = new List<string>();

        foreach (var recipient in recipients.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()))
        {
            if (recipient.Contains('@'))
            {
                resolved.Add(recipient);
                continue;
            }

            var recipientMatches = await ResolveRecipientTokenToEmailsAsync(recipient);
            if (recipientMatches.Count > 0)
            {
                resolved.AddRange(recipientMatches);
            }
            else
            {
                if (enforceGroupContactOnly)
                {
                    unresolved.Add(recipient);
                }
                else
                {
                    resolved.Add(recipient);
                }
            }
        }

        if (enforceGroupContactOnly && unresolved.Count > 0)
        {
            _logger.LogWarning("Preview recipient resolution dropped {Count} unresolved To token(s): {Recipients}", unresolved.Count, string.Join(", ", unresolved));
        }

        return resolved
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<List<string>> GetUnresolvedToRecipientTokensAsync(IEnumerable<string>? toRecipientTokens)
    {
        if (toRecipientTokens is null)
        {
            return new List<string>();
        }

        var unresolved = new List<string>();
        foreach (var token in toRecipientTokens.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()))
        {
            if (token.Contains('@'))
            {
                continue;
            }

            var resolvedEmails = await ResolveRecipientTokenToEmailsAsync(token);
            if (resolvedEmails.Count == 0)
            {
                unresolved.Add(token);
            }
        }

        return unresolved
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<List<string>> ResolveRecipientTokenToEmailsAsync(string recipientToken)
    {
        var resolved = new List<string>();

        var appByCode = await _mediator.SendAsync(new GetSMSApplicationGroupByCodeQuery(recipientToken), CancellationToken.None);
        if (appByCode.IsSuccess && !string.IsNullOrWhiteSpace(appByCode.Value?.ContactEmail))
        {
            resolved.Add(appByCode.Value.ContactEmail.Trim());
        }

        var stakeholderByCode = await _mediator.SendAsync(new GetSMSStakeholderGroupByCodeQuery(recipientToken), CancellationToken.None);
        if (stakeholderByCode.IsSuccess && !string.IsNullOrWhiteSpace(stakeholderByCode.Value?.ContactEmail))
        {
            resolved.Add(stakeholderByCode.Value.ContactEmail.Trim());
        }

        var orgByCode = await _mediator.SendAsync(new GetSMSOrganizationalGroupByCodeQuery(recipientToken), CancellationToken.None);
        if (orgByCode.IsSuccess && !string.IsNullOrWhiteSpace(orgByCode.Value?.ContactEmail))
        {
            resolved.Add(orgByCode.Value.ContactEmail.Trim());
        }

        var appByUserCode = await _mediator.SendAsync(new GetSMSApplicationGroupsByUserCodeQuery(recipientToken), CancellationToken.None);
        if (appByUserCode.IsSuccess && appByUserCode.Value is not null)
        {
            resolved.AddRange(appByUserCode.Value
                .Where(g => !string.IsNullOrWhiteSpace(g.ContactEmail))
                .Select(g => g.ContactEmail!.Trim()));
        }

        var stakeholderByUserCode = await _mediator.SendAsync(new GetSMSStakeholderGroupsByUserCodeQuery(recipientToken), CancellationToken.None);
        if (stakeholderByUserCode.IsSuccess && stakeholderByUserCode.Value is not null)
        {
            resolved.AddRange(stakeholderByUserCode.Value
                .Where(g => !string.IsNullOrWhiteSpace(g.ContactEmail))
                .Select(g => g.ContactEmail!.Trim()));
        }

        var orgByUserCode = await _mediator.SendAsync(new GetSMSOrganizationalGroupsByUserCodeQuery(recipientToken), CancellationToken.None);
        if (orgByUserCode.IsSuccess && orgByUserCode.Value is not null)
        {
            resolved.AddRange(orgByUserCode.Value
                .Where(g => !string.IsNullOrWhiteSpace(g.ContactEmail))
                .Select(g => g.ContactEmail!.Trim()));
        }

        return resolved
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task CancelQueueEvent(string queueCode)
    {
        try
        {
            _isProcessing = true;
            StateHasChanged();

            _logger.LogInformation("Cancelling queue event {QueueCode}", queueCode);

            var result = await _mediator.SendAsync(
                new CancelQueuedEventCommand(queueCode, "ManualUI"),
                CancellationToken.None);

            if (result.IsSuccess)
            {
                await _notificationHelper.ShowInfoAsync("Queue Event Cancelled: Queue event cancelled successfully.", 3000);

                _logger.LogInformation("Successfully cancelled queue event {QueueCode}", queueCode);
            }
            else
            {
                await _notificationHelper.ShowErrorAsync($"Queue Event Cancellation Failed: {result.Error.Message}", 4000);

                _logger.LogWarning("Failed to cancel queue event {QueueCode}: {Error}", queueCode, result.Error.Message);
            }

            // Refresh the data
            await LoadQueuedEvents();
            await LoadStatistics();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while cancelling queue event {QueueCode}", queueCode);
            await _notificationHelper.ShowErrorAsync("Queue Event Cancellation Error: An unexpected error occurred during queue event cancellation.", 4000);
        }
        finally
        {
            _isProcessing = false;
            StateHasChanged();
        }
    }

    private async Task RebuildQueuedEmailEvent(string queueCode)
    {
        try
        {
            var confirmed = await _dialogService.Confirm(
                "Rebuild this queued email event and cancel the original queue event?",
                "Rebuild Queued Email Event",
                new ConfirmOptions()
                {
                    OkButtonText = "Rebuild",
                    CancelButtonText = "Cancel"
                });

            if (confirmed != true)
            {
                return;
            }

            _isProcessing = true;
            StateHasChanged();

            _logger.LogInformation("Rebuilding queued email event {QueueCode}", queueCode);

            var result = await _mediator.SendAsync(
                new RebuildQueuedEmailEventCommand(queueCode, "ManualUI"),
                CancellationToken.None);

            if (result.IsSuccess)
            {
                await _notificationHelper.ShowSuccessAsync($"Queued Email Event Rebuilt: Rebuilt as queue event {result.Value} (not sent).", 4000);

                _logger.LogInformation("Successfully rebuilt queued email event {OldQueueCode} as {NewQueueCode}", queueCode, result.Value);
            }
            else
            {
                await _notificationHelper.ShowErrorAsync($"Queued Email Event Rebuild Failed: {result.Error.Message}", 4000);

                _logger.LogWarning("Failed to rebuild queued email event {QueueCode}: {Error}", queueCode, result.Error.Message);
            }

            await LoadQueuedEvents();
            await LoadStatistics();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while rebuilding queued email event {QueueCode}", queueCode);
            await _notificationHelper.ShowErrorAsync("Rebuild Error: An unexpected error occurred during queued email event rebuild.", 4000);
        }
        finally
        {
            _isProcessing = false;
            StateHasChanged();
        }
    }

    private async Task ExecuteAllPending()
    {
        try
        {
            _isProcessing = true;
            StateHasChanged();

            _logger.LogInformation("Executing all pending queue events (Type filter: {EventType})", _eventTypeFilter);

            var result = await _mediator.SendAsync(
                new ExecuteAllPendingQueuedEventsCommand(_eventTypeFilter, "ManualUI"),
                CancellationToken.None);

            if (result.IsSuccess)
            {
                await _notificationHelper.ShowSuccessAsync($"Queue Event Batch Execution Complete: Successfully executed {result.Value} pending queue events.", 4000);

                _logger.LogInformation("Successfully executed {EventCount} pending queue events", result.Value);
            }
            else
            {
                await _notificationHelper.ShowWarningAsync($"Queue Event Batch Execution Issues: {result.Error.Message}", 5000);

                _logger.LogWarning("Batch execution had issues: {Error}", result.Error.Message);
            }

            // Refresh the data
            await LoadQueuedEvents();
            await LoadStatistics();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while executing all pending queue events");
            await _notificationHelper.ShowErrorAsync("Queue Event Batch Execution Error: An unexpected error occurred during queue event batch execution.", 4000);
        }
        finally
        {
            _isProcessing = false;
            StateHasChanged();
        }
    }

    private async Task ClearCompleted()
    {
        try
        {
            _isProcessing = true;
            StateHasChanged();

            _logger.LogInformation("Clearing completed queue events");

            var result = await _mediator.SendAsync(
                new ClearCompletedQueuedEventsCommand(),
                CancellationToken.None);

            if (result.IsSuccess)
            {
                await _notificationHelper.ShowInfoAsync($"Cleanup Complete: Cleared {result.Value} completed queue events.", 3000);

                _logger.LogInformation("Successfully cleared {EventCount} completed queue events", result.Value);
            }
            else
            {
                await _notificationHelper.ShowErrorAsync($"Cleanup Failed: {result.Error.Message}", 4000);

                _logger.LogWarning("Failed to clear completed queue events: {Error}", result.Error.Message);
            }

            // Refresh the data
            await LoadQueuedEvents();
            await LoadStatistics();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while clearing completed queue events");
            await _notificationHelper.ShowErrorAsync("Cleanup Error: An unexpected error occurred during cleanup.", 4000);
        }
        finally
        {
            _isProcessing = false;
            StateHasChanged();
        }
    }

    private async Task ClearQueue()
    {
        try
        {
            var confirmed = await _dialogService.Confirm(
                "Are you sure you want to clear ALL queue events? This will remove all pending, processed, and failed queue events.",
                "Clear All Queue Events",
                new ConfirmOptions()
                {
                    OkButtonText = "Yes, Clear All",
                    CancelButtonText = "Cancel"
                });

            if (confirmed != true) return;

            _isProcessing = true;
            StateHasChanged();

            _logger.LogWarning("Clearing ALL queue events - Database truncate/reimport scenario");

            var result = await _mediator.SendAsync(
                new ClearAllQueuedEventsCommand(),
                CancellationToken.None);

            if (result.IsSuccess)
            {
                await _notificationHelper.ShowSuccessAsync($"Queue Cleared: Cleared all {result.Value} queue events.", 3000);

                _logger.LogInformation("Successfully cleared all {EventCount} queue events", result.Value);
            }
            else
            {
                await _notificationHelper.ShowErrorAsync($"Clear Failed: {result.Error.Message}", 4000);

                _logger.LogWarning("Failed to clear queue: {Error}", result.Error.Message);
            }

            // Refresh the data
            await LoadQueuedEvents();
            await LoadStatistics();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while clearing queue");
            await _notificationHelper.ShowErrorAsync("Clear Error: An unexpected error occurred during queue clear.", 4000);
        }
        finally
        {
            _isProcessing = false;
            StateHasChanged();
        }
    }

    #endregion

    #region UI Methods

    private async Task ShowQueueEventDetails(QueuedEvent queuedEvent)
    {
        try
        {
            _selectedQueueEvent = queuedEvent;
            _showQueueEventDetailsModal = true;
            await InvokeAsync(StateHasChanged);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to show event details for queue event {QueueCode}", queuedEvent.QueueCode);
            await _notificationHelper.ShowErrorAsync("Display Error: Could not display queue event details.", 3000);
        }
    }

    private Task CloseQueueEventDetailsModal()
    {
        _showQueueEventDetailsModal = false;
        _selectedQueueEvent = null;
        return Task.CompletedTask;
    }

    private Task CloseEventBusDesignMapModal()
    {
        _showEventBusDesignMapModal = false;
        return Task.CompletedTask;
    }

    private static BadgeStyle GetStatusBadgeStyle(QueuedEventStatus status)
    {
        return status switch
        {
            var s when s == QueuedEventStatus.Pending => BadgeStyle.Warning,
            var s when s == QueuedEventStatus.Processing => BadgeStyle.Base,
            var s when s == QueuedEventStatus.Processed => BadgeStyle.Success,
            var s when s == QueuedEventStatus.Failed => BadgeStyle.Danger,
            var s when s == QueuedEventStatus.Cancelled => BadgeStyle.Secondary,
            _ => BadgeStyle.Light
        };
    }

    private static BadgeStyle GetCategoryBadgeStyle(EventCategory category)
    {
        return category switch
        {
            var c when c == EventCategory.DomainEvent => BadgeStyle.Primary,
            var c when c == EventCategory.IntegrationEvent => BadgeStyle.Warning,
            var c when c == EventCategory.UIEvent => BadgeStyle.Base,
            _ => BadgeStyle.Light
        };
    }

    private static BadgeStyle GetPriorityBadgeStyle(EventPriority priority)
    {
        if (priority == EventPriority.Critical)
        {
            return BadgeStyle.Danger;
        }

        if (priority == EventPriority.High)
        {
            return BadgeStyle.Warning;
        }

        if (priority == EventPriority.Normal)
        {
            return BadgeStyle.Primary;
        }

        if (priority == EventPriority.Low)
        {
            return BadgeStyle.Secondary;
        }

        return BadgeStyle.Light;
    }

    #endregion

    #region UI Event Handling

    /// <summary>
    /// Deserializes UI event data for notification processing
    /// </summary>
    private Dictionary<string, object>? DeserializeUIEventData(string eventData)
    {
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(eventData);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to deserialize UI event data");
            return null;
        }
    }

    /// <summary>
    /// Shows actual NotificationService popup for UI events
    /// DEMONSTRATION: This is where UI events trigger real user notifications!
    /// </summary>
    private void ShowUIEventNotification(Dictionary<string, object> uiEventData)
    {
        try
        {
            // Extract notification details from UI event
            var message = uiEventData.ContainsKey("Message") ? uiEventData["Message"]?.ToString() : "UI Event Executed";
            var priority = uiEventData.ContainsKey("Priority") ? uiEventData["Priority"]?.ToString() : "Normal";
            var eventType = uiEventData.ContainsKey("EventType") ? uiEventData["EventType"]?.ToString() : "UIEvent";

            var priorityValue = priority ?? "Normal";
            var eventTypeValue = eventType ?? "UIEvent";

            var severity = GetNotificationSeverityFromPriority(priorityValue);
            var summary = GetNotificationSummaryFromEventType(eventTypeValue, priorityValue);
            var duration = GetNotificationDurationFromPriority(priorityValue);

            _logger.LogInformation("[UI NOTIFICATION] Showing notification: {Summary} - {Message}", summary, message);

            switch (severity)
            {
                case NotificationSeverity.Success:
                    _ = _notificationHelper.ShowSuccessAsync($"{summary}: {message ?? "UI Event notification"}", duration);
                    break;
                case NotificationSeverity.Warning:
                    _ = _notificationHelper.ShowWarningAsync($"{summary}: {message ?? "UI Event notification"}", duration);
                    break;
                case NotificationSeverity.Error:
                    _ = _notificationHelper.ShowErrorAsync($"{summary}: {message ?? "UI Event notification"}", duration);
                    break;
                default:
                    _ = _notificationHelper.ShowInfoAsync($"{summary}: {message ?? "UI Event notification"}", duration);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to show UI event notification");
        }
    }

    /// <summary>
    /// Maps UI event priority to notification severity
    /// </summary>
    private NotificationSeverity GetNotificationSeverityFromPriority(string priority)
    {
        return priority switch
        {
            "Critical" => NotificationSeverity.Error,
            "High" => NotificationSeverity.Warning,
            "Normal" => NotificationSeverity.Info,
            "Low" => NotificationSeverity.Success,
            _ => NotificationSeverity.Info
        };
    }

    /// <summary>
    /// Generates notification summary based on event type and priority
    /// </summary>
    private string GetNotificationSummaryFromEventType(string eventType, string priority)
    {
        return eventType switch
        {
            "HazardCreatedNotification" => priority switch
            {
                "Critical" => "?? Critical Hazard Alert",
                "High" => "? High Priority Hazard",
                "Normal" => "?? New Hazard Reported",
                _ => "? Hazard Notification"
            },
            "TestUIEvent" => "?? UI Test Event",
            _ => $"?? {eventType} Notification"
        };
    }

    /// <summary>
    /// Gets notification duration based on priority
    /// </summary>
    private int GetNotificationDurationFromPriority(string priority)
    {
        return priority switch
        {
            "Critical" => 10000, // 10 seconds for critical
            "High" => 7000,      // 7 seconds for high  
            "Normal" => 5000,    // 5 seconds for normal
            "Low" => 3000,       // 3 seconds for low
            _ => 5000            // Default 5 seconds
        };
    }

    #endregion

    #region Helper Classes

    private static bool IsStatus(QueuedEventStatus? actual, QueuedEventStatus expected)
        => actual is not null
            && string.Equals(actual.Value, expected.Value, StringComparison.OrdinalIgnoreCase);

    private static bool IsEventCategory(EventCategory? actual, EventCategory expected)
        => actual is not null
            && string.Equals(actual.Value, expected.Value, StringComparison.OrdinalIgnoreCase);

    private record FilterOption<T>(T Value, string Text);

    #endregion
}

