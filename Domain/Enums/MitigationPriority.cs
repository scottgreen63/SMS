//-----------------------------------------------------------------------
// <copyright file="MitigationPriority.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: SmartEnum-style mitigation priority values.
//-----------------------------------------------------------------------

using SMS_Domain.Common;

namespace SMS_Domain.Enums;

/// <summary>
/// Mitigation priority values used for approval workflow and escalation.
/// </summary>
public abstract class MitigationPriority : BaseEnum<MitigationPriority>
{
    protected MitigationPriority(string value, string name, string description, int rank) : base(value, name)
    {
        Description = description;
        Rank = rank;
    }

    public string Description { get; }
    public int Rank { get; }

    public static readonly MitigationPriority Low = new LowPriority();
    public static readonly MitigationPriority Medium = new MediumPriority();
    public static readonly MitigationPriority High = new HighPriority();
    public static readonly MitigationPriority Critical = new CriticalPriority();
    public static readonly MitigationPriority Emergency = new EmergencyPriority();

    private sealed class LowPriority : MitigationPriority
    {
        public LowPriority() : base("LOW", "Low", "Low urgency mitigation action.", 0)
        {
        }
    }

    private sealed class MediumPriority : MitigationPriority
    {
        public MediumPriority() : base("MEDIUM", "Medium", "Moderate urgency mitigation action.", 1)
        {
        }
    }

    private sealed class HighPriority : MitigationPriority
    {
        public HighPriority() : base("HIGH", "High", "High urgency mitigation action.", 2)
        {
        }
    }

    private sealed class CriticalPriority : MitigationPriority
    {
        public CriticalPriority() : base("CRITICAL", "Critical", "Critical mitigation action requiring rapid approval.", 3)
        {
        }
    }

    private sealed class EmergencyPriority : MitigationPriority
    {
        public EmergencyPriority() : base("EMERGENCY", "Emergency", "Emergency mitigation action requiring immediate response.", 4)
        {
        }
    }
}