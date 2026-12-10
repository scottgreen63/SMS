//--------------------------------------------------------------
// <copyright file="SMSApplicationUser.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: SMS application user entity representing smsapplicationuser with authentication and authorization capabilities.
//                  Domain entity implementing business rules and invariants
//                  following Domain-Driven Design principles.
// </copyright>
//-----------------------------------------------------------------------

namespace SMS_Domain.Entities;

/// <summary>
/// Represents an SMS application user entity for system administrators and application-level users
/// </summary>
public sealed class SMSApplicationUser : BaseUser
{
    // Simple constructors

    public SMSApplicationUser(SMSApplicationUserID id) : base(id, string.Empty, DateTime.Now)
    {
        ApplicationUserId = id;
    }

    // Simple properties with public setters
    public SMSApplicationUserID ApplicationUserId { get; set; }
    public string ContactEmail { get; set; } = string.Empty;
   
}

