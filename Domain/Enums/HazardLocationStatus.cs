//-----------------------------------------------------------------------
// <copyright file="HazardLocationStatus.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: SmartEnum-style status values for hazard location lifecycle.
//-----------------------------------------------------------------------

using SMS_Domain.Common;

namespace SMS_Domain.Enums;

/// <summary>
/// Hazard location status values.
/// </summary>
public abstract class HazardLocationStatus : BaseEnum<HazardLocationStatus>
{
    protected HazardLocationStatus(string value, string name, string description) : base(value, name)
    {
        Description = description;
    }

    public string Description { get; }

    public static readonly HazardLocationStatus Active = new ActiveStatus();
    public static readonly HazardLocationStatus Inactive = new InactiveStatus();
    public static readonly HazardLocationStatus Pending = new PendingStatus();

    private sealed class ActiveStatus : HazardLocationStatus
    {
        public ActiveStatus() : base("ACTIVE", "Active", "Location is active and usable.")
        {
        }
    }

    private sealed class InactiveStatus : HazardLocationStatus
    {
        public InactiveStatus() : base("INACTIVE", "Inactive", "Location is inactive and not currently used.")
        {
        }
    }

    private sealed class PendingStatus : HazardLocationStatus
    {
        public PendingStatus() : base("PENDING", "Pending", "Location is pending validation or activation.")
        {
        }
    }
}