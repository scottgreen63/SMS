using System;
using System.Linq;
using System.Net.Mail;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using SMS_Application.Interfaces;
using SMS_Application.Services;
using SMS_Domain.Entities;
using SMS3.Components.Shared.UIHelpers;
using SMS3.Configuration.Extensions;


public class IntegratedEmailComposeBase : ComponentBase
{
    [Inject] protected DialogService DialogService { get; set; } = default!;
    [Inject] protected IEmailSender EmailSender { get; set; } = default!;
    [Inject] protected IOptions<SmtpEmailConfiguration> SmtpEmailOptions { get; set; } = default!;
    [Inject] protected INotificationHelper NotificationHelper { get; set; } = default!;
    [Inject] protected IConfiguration Configuration { get; set; } = default!;

    [Parameter] public EmailNotification? InitialModel { get; set; }
    [Parameter] public bool PreviewOnly { get; set; }
    [Parameter] public bool DeferSendToQueueExecution { get; set; }
    [Parameter] public string? DialogTitleOverride { get; set; }

    protected EmailNotification Model { get; private set; } = new();
    protected bool ShowCc { get; set; }
    protected bool ShowBcc { get; set; }
    protected bool IsSending { get; set; }
    protected string? SelectedAttachmentName { get; set; }
    protected string DialogTitle { get; set; } = "New message";
    protected string CcEntryText { get; set; } = string.Empty;
    private EmailNotification? _lastInitialModelReference;
    protected long MaxFileUploadSizeBytes => Configuration.GetMaxFileUploadSizeBytes();
    protected string AcceptedFileExtensions => Configuration.GetAcceptedFileExtensions();

    protected bool HasValidToRecipients => Model.To.Any(r => !string.IsNullOrWhiteSpace(r));
    protected bool IsSendBlocked => Model.HasToValidationError || !HasValidToRecipients;

    protected override void OnInitialized()
    {
        HydrateModelFromParameters();
    }

    protected override void OnParametersSet()
    {
        HydrateModelFromParameters();
    }

    private void HydrateModelFromParameters()
    {
        var shouldRehydrateModel = !ReferenceEquals(_lastInitialModelReference, InitialModel);
        if (shouldRehydrateModel)
        {
            if (InitialModel != null)
            {
                Model = new EmailNotification
                {
                    To = InitialModel.To?.Distinct().ToList() ?? new(),
                    Cc = InitialModel.Cc?.Distinct().ToList() ?? new(),
                    Bcc = InitialModel.Bcc?.Distinct().ToList() ?? new(),
                    Subject = InitialModel.Subject ?? string.Empty,
                    BodyHtml = InitialModel.BodyHtml ?? string.Empty,
                    Attachments = InitialModel.Attachments?.Select(a => new MailAttachment
                    {
                        FileName = a.FileName,
                        Content = a.Content,
                        ContentType = a.ContentType
                    }).ToList() ?? new()
                };
            }
            else
            {
                Model = new EmailNotification();
            }

            ShowCc = (Model.Cc?.Count ?? 0) > 0;
            ShowBcc = (Model.Bcc?.Count ?? 0) > 0;

            if (!string.IsNullOrWhiteSpace(Model.Subject)
                && Model.Subject.Contains("Mitigation Approval Required", StringComparison.OrdinalIgnoreCase))
            {
                DialogTitle = "Mitigation Approval Request";
            }

            _lastInitialModelReference = InitialModel;
        }

        EnsureConfiguredFromAddressInCc();
        ShowCc = true;

        if (!string.IsNullOrWhiteSpace(DialogTitleOverride))
        {
            DialogTitle = DialogTitleOverride;
        }
    }

    protected void ToggleCc() => ShowCc = !ShowCc;
    protected void ToggleBcc() => ShowBcc = !ShowBcc;

    protected void OnRecipientsChanged(object? _ = null)
    {
        // Normalize separators (comma, semicolon, spaces) that Chips may accept as text additions
        Model.To = NormalizeList(Model.To);
        Model.Cc = NormalizeList(Model.Cc);
        Model.Bcc = NormalizeList(Model.Bcc);
    }

    protected void AddCcRecipient()
    {
        if (PreviewOnly)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(CcEntryText))
        {
            return;
        }

        var entries = CcEntryText
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(v => v.Trim())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .ToList();

        foreach (var entry in entries)
        {
            if (!Model.Cc.Contains(entry, StringComparer.OrdinalIgnoreCase))
            {
                Model.Cc.Add(entry);
            }
        }

        Model.Cc = NormalizeList(Model.Cc);
        CcEntryText = string.Empty;
    }

    protected void AddCcRecipientOnEnter(KeyboardEventArgs args)
    {
        if (string.Equals(args.Key, "Enter", StringComparison.OrdinalIgnoreCase))
        {
            AddCcRecipient();
        }
    }

    protected void RemoveCcRecipient(string email)
    {
        if (PreviewOnly)
        {
            return;
        }

        var existing = Model.Cc.FirstOrDefault(v => string.Equals(v, email, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(existing))
        {
            Model.Cc.Remove(existing);
        }
    }

    private static System.Collections.Generic.List<string> NormalizeList(System.Collections.Generic.IEnumerable<string>? source)
    {
        var result = new System.Collections.Generic.List<string>();
        if (source == null) return result;

        foreach (var token in source)
        {
            var parts = token
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .Where(p => !string.IsNullOrWhiteSpace(p));

            foreach (var p in parts)
            {
                if (!result.Contains(p, StringComparer.OrdinalIgnoreCase))
                {
                    result.Add(p);
                }
            }
        }
        return result;
    }

    protected async Task SendAsync()
    {
        if (IsSending) return;

        if (DeferSendToQueueExecution)
        {
            await NotificationHelper.ShowSuccessAsync("Email approved. It has been queued for execution.");
            DialogService.Close(true);
            return;
        }

        // Basic validation to keep things Outlook-simple
        Model.To = NormalizeList(Model.To);
        Model.Cc = NormalizeList(Model.Cc);
        Model.Bcc = NormalizeList(Model.Bcc);

        if (Model.HasToValidationError)
        {
            var validationMessage = string.IsNullOrWhiteSpace(Model.ToValidationMessage)
                ? "No valid group ContactEmail recipients were resolved for the To field."
                : Model.ToValidationMessage;

            await NotificationHelper.ShowErrorAsync($"Cannot send: {validationMessage}");
            return;
        }

        var errors = ValidateModel(Model);
        if (errors.Any())
        {
            await NotificationHelper.ShowErrorAsync($"Cannot send: {string.Join(Environment.NewLine, errors)}");
            return;
        }

        try
        {
            IsSending = true;

            // Build the lightweight mail request (backend-independent)
            Model.Subject = Model.Subject?.Trim() ?? string.Empty;
            Model.BodyHtml ??= string.Empty;
            await EmailSender.SendAsync(Model);

            await NotificationHelper.ShowSuccessAsync("Message sent. Your email has been sent.");

            DialogService.Close(true);
        }
        catch (Exception ex)
        {
            await NotificationHelper.ShowErrorAsync($"Send failed: {ex.Message}");
        }
        finally
        {
            IsSending = false;
        }
    }

    protected void Close()
    {
        DialogService.Close(false);
    }

    protected async Task AddAttachmentAsync(InputFileChangeEventArgs e)
    {
        if (PreviewOnly)
        {
            return;
        }

        foreach (var file in e.GetMultipleFiles())
        {
            try
            {
                if (!Configuration.IsFileExtensionAllowed(file.Name))
                {
                    await NotificationHelper.ShowWarningAsync($"Attachment skipped: {file.Name}: file type is not allowed by configuration policy.");
                    continue;
                }

                await using var stream = file.OpenReadStream(MaxFileUploadSizeBytes);
                using var memoryStream = new MemoryStream();
                await stream.CopyToAsync(memoryStream);

                Model.Attachments.Add(new MailAttachment
                {
                    FileName = file.Name,
                    Content = memoryStream.ToArray(),
                    ContentType = string.IsNullOrWhiteSpace(file.ContentType)
                        ? "application/octet-stream"
                        : file.ContentType
                });

            }
            catch (Exception ex)
            {
                await NotificationHelper.ShowWarningAsync($"Attachment skipped: {file.Name}: {ex.Message}");
            }
        }
    }

    protected void RemoveAttachment(MailAttachment attachment)
    {
        if (PreviewOnly)
        {
            return;
        }

        Model.Attachments.Remove(attachment);
    }

    private static System.Collections.Generic.List<string> ValidateModel(EmailNotification m)
    {
        var errors = new System.Collections.Generic.List<string>();

        if (m.To == null || m.To.Count == 0)
            errors.Add("At least one recipient (To) is required.");

        // Validate email syntax using .NET's MailAddress (for most cases)
        void ValidateList(System.Collections.Generic.IEnumerable<string>? list, string label)
        {
            if (list == null) return;
            foreach (var addr in list)
            {
                var trimmed = addr.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                try { _ = new MailAddress(trimmed); }
                catch { errors.Add($"{label} contains an invalid email: {trimmed}"); }
            }
        }

        ValidateList(m.To, "To");
        ValidateList(m.Cc, "Cc");
        ValidateList(m.Bcc, "Bcc");

        // Optional: subject not strictly required (Outlook allows empty subject with a prompt; we'll allow)
        // Optional: bodyHtml can be empty

        return errors;
    }

    protected string GetConfiguredFromAddress()
    {
        return SmtpEmailOptions?.Value?.FromEmail?.Trim() ?? string.Empty;
    }

    private void EnsureConfiguredFromAddressInCc()
    {
        var configuredFromAddress = GetConfiguredFromAddress();
        if (string.IsNullOrWhiteSpace(configuredFromAddress))
        {
            return;
        }

        if (!Model.Cc.Contains(configuredFromAddress, StringComparer.OrdinalIgnoreCase))
        {
            Model.Cc.Add(configuredFromAddress);
            Model.Cc = NormalizeList(Model.Cc);
        }
    }
}
