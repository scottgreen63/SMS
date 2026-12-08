using Microsoft.Extensions.Configuration;
using SMS_Application.Configuration;

namespace SMS3.Configuration.Extensions;

public static class FileUploadConfigurationExtensions
{
    private const long DefaultMaxFileUploadSizeBytes = 50L * 1024L * 1024L;
    private static readonly RequestValidationConfiguration _defaults = new();

    public static long GetMaxFileUploadSizeBytes(this IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configuredValue = configuration.GetValue<long>("RequestValidation:MaxFileUploadSize");
        return configuredValue > 0 ? configuredValue : DefaultMaxFileUploadSizeBytes;
    }

    public static int GetMaxFileUploadSizeForRadzen(this IConfiguration configuration)
    {
        var sizeInBytes = configuration.GetMaxFileUploadSizeBytes();
        if (sizeInBytes > int.MaxValue)
        {
            return int.MaxValue;
        }

        if (sizeInBytes < 1024)
        {
            return 1024;
        }

        return (int)sizeInBytes;
    }

    public static string[] GetAllowedFileExtensions(this IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configured = configuration.GetSection("RequestValidation:AllowedFileExtensions").Get<string[]>();
        var source = configured is { Length: > 0 } ? configured : _defaults.AllowedFileExtensions;
        return NormalizeExtensions(source).ToArray();
    }

    public static string[] GetBlockedFileExtensions(this IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configured = configuration.GetSection("RequestValidation:BlockedFileExtensions").Get<string[]>();
        var source = configured is { Length: > 0 } ? configured : _defaults.BlockedFileExtensions;
        return NormalizeExtensions(source).ToArray();
    }

    public static bool IsFileExtensionAllowed(this IConfiguration configuration, string fileNameOrExtension)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var extension = NormalizeExtensionValue(fileNameOrExtension);
        if (string.IsNullOrWhiteSpace(extension))
        {
            return false;
        }

        var allowed = configuration.GetAllowedFileExtensions();
        if (allowed.Length > 0)
        {
            return allowed.Contains(extension, StringComparer.OrdinalIgnoreCase);
        }

        var blocked = configuration.GetBlockedFileExtensions();
        return !blocked.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    public static string GetAcceptedFileExtensions(this IConfiguration configuration)
    {
        var allowed = configuration.GetAllowedFileExtensions();
        return allowed.Length > 0
            ? string.Join(',', allowed)
            : string.Empty;
    }

    public static string GetAllowedFileExtensionsDisplay(this IConfiguration configuration)
    {
        var allowed = configuration.GetAllowedFileExtensions();
        return allowed.Length > 0
            ? string.Join(", ", allowed.Select(ext => ext.TrimStart('.').ToUpperInvariant()))
            : "Configured by policy";
    }

    private static IEnumerable<string> NormalizeExtensions(IEnumerable<string>? extensions)
    {
        if (extensions is null)
        {
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in extensions)
        {
            var normalized = NormalizeExtensionValue(value);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                continue;
            }

            if (seen.Add(normalized))
            {
                yield return normalized;
            }
        }
    }

    private static string NormalizeExtensionValue(string? fileNameOrExtension)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrExtension))
        {
            return string.Empty;
        }

        var trimmed = fileNameOrExtension.Trim();
        var extension = Path.GetExtension(trimmed);
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = trimmed.StartsWith('.') ? trimmed : $".{trimmed}";
        }

        return extension.ToLowerInvariant();
    }
}