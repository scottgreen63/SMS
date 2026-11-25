//-----------------------------------------------------------------------
// <copyright file="EmailPriority.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: SmartEnum-style email priority values.
//-----------------------------------------------------------------------

using SMS_Domain.Common;

namespace SMS_Domain.Enums;

/// <summary>
/// Priority values for email delivery workflows.
/// </summary>
public abstract class EmailPriority : BaseEnum<EmailPriority>
{
    protected EmailPriority(string value, string name, string description, int rank) : base(value, name)
    {
        Description = description;
        Rank = rank;
    }

    public string Description { get; }
    public int Rank { get; }

    public static readonly EmailPriority Low = new LowPriority();
    public static readonly EmailPriority Normal = new NormalPriority();
    public static readonly EmailPriority High = new HighPriority();
    public static readonly EmailPriority Urgent = new UrgentPriority();

    private sealed class LowPriority : EmailPriority
    {
        public LowPriority() : base("LOW", "Low", "Low priority email delivery.", 0)
        {
        }
    }

    private sealed class NormalPriority : EmailPriority
    {
        public NormalPriority() : base("NORMAL", "Normal", "Normal priority email delivery.", 1)
        {
        }
    }

    private sealed class HighPriority : EmailPriority
    {
        public HighPriority() : base("HIGH", "High", "High priority email delivery.", 2)
        {
        }
    }

    private sealed class UrgentPriority : EmailPriority
    {
        public UrgentPriority() : base("URGENT", "Urgent", "Urgent priority email delivery.", 3)
        {
        }
    }
}