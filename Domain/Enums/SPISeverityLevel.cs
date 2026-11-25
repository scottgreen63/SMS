//-----------------------------------------------------------------------
// <copyright file="SPISeverityLevel.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: SmartEnum-style severity levels for SPI threshold events.
//-----------------------------------------------------------------------

using SMS_Domain.Common;

namespace SMS_Domain.Enums;

/// <summary>
/// SPI severity levels for threshold violations.
/// </summary>
public abstract class SPISeverityLevel : BaseEnum<SPISeverityLevel>
{
    protected SPISeverityLevel(string value, string name, string description, int rank) : base(value, name)
    {
        Description = description;
        Rank = rank;
    }

    public string Description { get; }
    public int Rank { get; }

    public static readonly SPISeverityLevel Low = new LowLevel();
    public static readonly SPISeverityLevel Medium = new MediumLevel();
    public static readonly SPISeverityLevel High = new HighLevel();
    public static readonly SPISeverityLevel Critical = new CriticalLevel();

    private sealed class LowLevel : SPISeverityLevel
    {
        public LowLevel() : base("LOW", "Low", "Low severity threshold condition.", 0)
        {
        }
    }

    private sealed class MediumLevel : SPISeverityLevel
    {
        public MediumLevel() : base("MEDIUM", "Medium", "Medium severity threshold condition.", 1)
        {
        }
    }

    private sealed class HighLevel : SPISeverityLevel
    {
        public HighLevel() : base("HIGH", "High", "High severity threshold condition.", 2)
        {
        }
    }

    private sealed class CriticalLevel : SPISeverityLevel
    {
        public CriticalLevel() : base("CRITICAL", "Critical", "Critical severity threshold condition.", 3)
        {
        }
    }
}