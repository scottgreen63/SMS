namespace SMS_Application.Common;

public static class AuditLogNaming
{
    public static string ResolveFunctionName(string requestName)
    {
        return requestName
            .Replace("Command", string.Empty, StringComparison.Ordinal)
            .Replace("Query", string.Empty, StringComparison.Ordinal);
    }

    public static string ResolveModuleName(string requestName, string? resourceIdentifier = null)
    {
        if (!string.IsNullOrWhiteSpace(resourceIdentifier))
        {
            var separatorIndex = resourceIdentifier.IndexOf(':');
            if (separatorIndex > 0)
            {
                return resourceIdentifier[..separatorIndex];
            }
        }

        var functionName = ResolveFunctionName(requestName);
        var moduleName = functionName;

        if (moduleName.StartsWith("GetAll", StringComparison.Ordinal))
        {
            moduleName = moduleName[6..];
        }
        else if (moduleName.StartsWith("Get", StringComparison.Ordinal))
        {
            moduleName = moduleName[3..];
            var byIndex = moduleName.IndexOf("By", StringComparison.Ordinal);
            if (byIndex > 0)
            {
                moduleName = moduleName[..byIndex];
            }
        }
        else
        {
            foreach (var prefix in new[] { "Create", "Update", "Delete", "Purge", "Reset", "Assign", "Validate", "Record", "Execute", "Send" })
            {
                if (moduleName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    moduleName = moduleName[prefix.Length..];
                    break;
                }
            }
        }

        if (moduleName.Equals("AuditLogEntries", StringComparison.Ordinal))
        {
            return "AuditLog";
        }

        if (moduleName.EndsWith("ies", StringComparison.Ordinal) && moduleName.Length > 3)
        {
            return moduleName[..^3] + "y";
        }

        if (moduleName.EndsWith("s", StringComparison.Ordinal) && !moduleName.EndsWith("ss", StringComparison.Ordinal))
        {
            return moduleName[..^1];
        }

        return string.IsNullOrWhiteSpace(moduleName) ? "SMS_Audit" : moduleName;
    }
}
