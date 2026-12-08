using Microsoft.Extensions.Configuration;

namespace SMS3.Configuration.Extensions;

public static class ApplicationGroupConfigurationExtensions
{
    private const string InvestigatorsGroupCodeKey = "ApplicationGroups:InvestigatorsGroup";
    private const string RiskAssessorsGroupCodeKey = "ApplicationGroups:RiskAssessorsGroup";

    public static string GetInvestigatorsGroupCode(this IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetValue<string>(InvestigatorsGroupCodeKey)?.Trim() ?? string.Empty;
    }

    public static string GetRiskAssessorsGroupCode(this IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetValue<string>(RiskAssessorsGroupCodeKey)?.Trim() ?? string.Empty;
    }
}