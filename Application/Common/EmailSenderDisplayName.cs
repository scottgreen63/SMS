using Microsoft.Extensions.Hosting;

namespace SMS_Application.Common;

public static class EmailSenderDisplayName
{
    public static string Resolve(string? configuredName, IHostEnvironment environment)
    {
        var displayName = string.IsNullOrWhiteSpace(configuredName)
            ? "SMS Safety Management"
            : configuredName.Trim();

        if (environment.IsDevelopment()
            && !displayName.EndsWith(" TEST", StringComparison.OrdinalIgnoreCase))
        {
            displayName += " TEST";
        }

        return displayName;
    }

    public static string ApplyToHtml(string html, IHostEnvironment environment)
    {
        if (!environment.IsDevelopment()
            || string.IsNullOrEmpty(html)
            || html.Contains("Safety Management System TEST", StringComparison.OrdinalIgnoreCase))
        {
            return html;
        }

        return html.Replace(
            "Safety Management System",
            "Safety Management System TEST",
            StringComparison.Ordinal);
    }
}
