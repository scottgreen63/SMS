//-----------------------------------------------------------------------
// <copyright file="SPIComplianceStatus.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: SmartEnum-style compliance status values for SPI workflows.
//-----------------------------------------------------------------------

using SMS_Domain.Common;

namespace SMS_Domain.Enums;

/// <summary>
/// SPI compliance status values used by compliance evaluation events.
/// </summary>
public abstract class SPIComplianceStatus : BaseEnum<SPIComplianceStatus>
{
    protected SPIComplianceStatus(string value, string name, string description, int rank) : base(value, name)
    {
        Description = description;
        Rank = rank;
    }

    public string Description { get; }
    public int Rank { get; }

    public static readonly SPIComplianceStatus Unknown = new UnknownStatus();
    public static readonly SPIComplianceStatus Compliant = new CompliantStatus();
    public static readonly SPIComplianceStatus NonCompliant = new NonCompliantStatus();
    public static readonly SPIComplianceStatus AtRisk = new AtRiskStatus();
    public static readonly SPIComplianceStatus UnderReview = new UnderReviewStatus();

    private sealed class UnknownStatus : SPIComplianceStatus
    {
        public UnknownStatus() : base("UNKNOWN", "Unknown", "Compliance status is not available.", 0)
        {
        }
    }

    private sealed class CompliantStatus : SPIComplianceStatus
    {
        public CompliantStatus() : base("COMPLIANT", "Compliant", "SPI is meeting defined compliance thresholds.", 1)
        {
        }
    }

    private sealed class NonCompliantStatus : SPIComplianceStatus
    {
        public NonCompliantStatus() : base("NON_COMPLIANT", "Non-Compliant", "SPI is outside acceptable compliance thresholds.", 2)
        {
        }
    }

    private sealed class AtRiskStatus : SPIComplianceStatus
    {
        public AtRiskStatus() : base("AT_RISK", "At Risk", "SPI is approaching non-compliant thresholds.", 3)
        {
        }
    }

    private sealed class UnderReviewStatus : SPIComplianceStatus
    {
        public UnderReviewStatus() : base("UNDER_REVIEW", "Under Review", "SPI compliance requires additional review.", 4)
        {
        }
    }
}