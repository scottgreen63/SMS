//-----------------------------------------------------------------------
// <copyright file="Mappers.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: Entity mapping utilities providing conversion between domain entities and database models with validation.
//                  Infrastructure utility providing shared functionality
//                  for data access and external system integration.
// </copyright>
//-----------------------------------------------------------------------

using SMS_Domain.Entities;
using SMS_Domain.Enums;
using SMS_Domain.Interfaces;
using SMS_Domain.ValueObjects;

namespace SMS_Infrastructure.Common;

public static partial class Mappers
{
    #region Generic Helper Methods

    
    #endregion

    #region SMS Entity Mappers

    public static AuditLogEntry MapToAuditLogEntry(SqlDataReader reader)
    {
        var eventDateTime = reader.IsDBNull(FieldNames.fAuditLogEventDateTime)
            ? string.Empty
            : reader.GetValue<DateTime>(FieldNames.fAuditLogEventDateTime).ToString("yyyy-MM-dd HH:mm:ss.fff");

        var entry = new AuditLogEntry(new AuditLogEntryID(Guid.NewGuid().ToString("N")))
        {
            UserID = reader.GetValue<string>(FieldNames.fAuditLogUserID) ?? string.Empty,
            Workstation = reader.GetValue<string>(FieldNames.fAuditLogWorkstation) ?? string.Empty,
            EventDateTime = eventDateTime,
            MessageType = reader.GetValue<string>(FieldNames.fAuditLogMessageType) ?? string.Empty,
            Severity = reader.GetValue<string>(FieldNames.fAuditLogSeverity) ?? string.Empty,
            Module = reader.GetValue<string>(FieldNames.fAuditLogModule) ?? string.Empty,
            Function = reader.GetValue<string>(FieldNames.fAuditLogFunction) ?? string.Empty,
            Description = reader.GetValue<string>(FieldNames.fAuditLogDescription) ?? string.Empty
        };

        return entry;
    }

    /// <summary>
    /// Maps SqlDataReader to SMSApplicationUser entity
    /// </summary>
    public static SMSApplicationUser MapToSMSApplicationUser(SqlDataReader reader)
    {

        try
        {
            // Extract database values
            SMSApplicationUserID applicationuserId = new SMSApplicationUserID(reader.GetValue<string>(FieldNames.fSMSApplicationUserCode));
            SMSApplicationUser applicationUser = new SMSApplicationUser(applicationuserId);

            applicationUser.Code = reader.GetValue<string>(FieldNames.fSMSApplicationUserCode);
            applicationUser.FirstName = FirstName.Create(reader.GetValue<string>(FieldNames.fSMSApplicationUserFirstName)).Value;
            applicationUser.LastName = LastName.Create(reader.GetValue<string>(FieldNames.fSMSApplicationUserLastName)).Value;
            applicationUser.UserName = UserName.Create(reader.GetValue<string>(FieldNames.fSMSApplicationUserUserName)).Value;
            applicationUser.ContactEmail = reader.HasColumn(FieldNames.fSMSApplicationUserContactEmail)
                ? (reader.GetValue<string>(FieldNames.fSMSApplicationUserContactEmail) ?? string.Empty)
                : string.Empty;
            applicationUser.Password = Password.FromHash(reader.GetValue<string>(FieldNames.fSMSApplicationUserPassword), reader.GetDateTime(FieldNames.fCreatedDate), false);
            applicationUser.SMSUserType = SMSUserType.FromValue(reader.GetValue<string>(FieldNames.fSMSApplicationUserTypeCode));
            applicationUser.UserRole = new SMSUserRole(new SMSUserRoleID(reader.GetValue<string>(FieldNames.fSMSUserRoleCode)));
            applicationUser.IsActive = reader.GetBoolean(FieldNames.fSMSApplicationUserIsActive);
            applicationUser.LastLoginDate = reader.IsDBNull(FieldNames.fSMSApplicationUserLastLoginDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fSMSApplicationUserLastLoginDate);
            var applicationUserCompanyValue = reader.HasColumn(FieldNames.fSMSUserCompany)
                ? (reader.GetValue<string>(FieldNames.fSMSUserCompany) ?? string.Empty)
                : string.Empty;
            var resolvedApplicationUserCompany = SMSCompany.FromValue(applicationUserCompanyValue) ?? SMSCompany.FromCompany(applicationUserCompanyValue);
            applicationUser.Company = resolvedApplicationUserCompany?.Company ?? applicationUserCompanyValue;

            var applicationUserOrganizationValue = reader.HasColumn(FieldNames.fSMSUserOrganization)
                ? (reader.GetValue<string>(FieldNames.fSMSUserOrganization) ?? string.Empty)
                : string.Empty;
            var resolvedApplicationUserOrganization = SMSOrganization.FromValue(applicationUserOrganizationValue) ?? SMSOrganization.FromName(applicationUserOrganizationValue);
            applicationUser.Organization = resolvedApplicationUserOrganization?.Name ?? applicationUserOrganizationValue;
            var applicationUserTitleValue = reader.HasColumn(FieldNames.fSMSUserTitle)
                ? (reader.GetValue<string>(FieldNames.fSMSUserTitle) ?? string.Empty)
                : string.Empty;
            var resolvedApplicationUserTitle = SMSJobTitle.FromValue(applicationUserTitleValue) ?? SMSJobTitle.FromName(applicationUserTitleValue);
            applicationUser.Title = resolvedApplicationUserTitle?.Title ?? applicationUserTitleValue;
            applicationUser.JobFunction = reader.HasColumn(FieldNames.fSMSUserJobFunction) ? (reader.GetValue<string>(FieldNames.fSMSUserJobFunction) ?? string.Empty) : string.Empty;
            
            // ?? Two-Factor Authentication Properties - FIXED: Safe NULL handling
            applicationUser.TwoFactorSecretKey = reader.IsDBNull(FieldNames.fSMSApplicationUserTwoFactorSecretKey) ? 
                string.Empty : 
                reader.GetValue<string>(FieldNames.fSMSApplicationUserTwoFactorSecretKey) ?? string.Empty;
                
            applicationUser.TwoFactorEnabled = reader.IsDBNull(FieldNames.fSMSApplicationUserTwoFactorEnabled) ? 
                false : 
                reader.GetBoolean(FieldNames.fSMSApplicationUserTwoFactorEnabled);
                
            applicationUser.BackupCodes = reader.IsDBNull(FieldNames.fSMSApplicationUserBackupCodes) ? 
                string.Empty : 
                reader.GetValue<string>(FieldNames.fSMSApplicationUserBackupCodes) ?? string.Empty;
                
            applicationUser.TwoFactorSetupDate = reader.IsDBNull(FieldNames.fSMSApplicationUserTwoFactorSetupDate) ? 
                (DateTime?)null : 
                reader.GetDateTime(FieldNames.fSMSApplicationUserTwoFactorSetupDate);
                
            applicationUser.FailedTwoFactorAttempts = reader.IsDBNull(FieldNames.fSMSApplicationUserFailedTwoFactorAttempts) ? 
                0 : 
                reader.GetInt32(FieldNames.fSMSApplicationUserFailedTwoFactorAttempts);
                
            applicationUser.TwoFactorLockedUntil = reader.IsDBNull(FieldNames.fSMSApplicationUserTwoFactorLockedUntil) ? 
                (DateTime?)null : 
                reader.GetDateTime(FieldNames.fSMSApplicationUserTwoFactorLockedUntil);
            
            applicationUser.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
            applicationUser.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
            applicationUser.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
            applicationUser.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fUpdatedDate);

            return applicationUser;
        }

        catch (Exception ex)
        {
            throw new InvalidOperationException($"Error mapping SqlDataReader to SMSApplicationUser: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Maps SqlDataReader to QueuedEvent entity.
    /// </summary>
    public static QueuedEvent MapToQueuedEvent(SqlDataReader reader)
    {
        var queueGuidRaw = reader.GetValue<string>(FieldNames.fEventQueueGuid);
        var queueCodeRaw = reader.GetValue<string>(FieldNames.fEventQueueCode);

        return new QueuedEvent(new EventQueueID(queueCodeRaw))
        {
            QueueGuid = Guid.TryParse(queueGuidRaw, out var queueGuid) ? queueGuid : Guid.NewGuid(),
            EventCategory = EventCategory.FromId(reader.GetValue<int>(FieldNames.fEventQueueEventCategory)) ?? EventCategory.DomainEvent,
            EventType = reader.GetValue<string>(FieldNames.fEventQueueEventType) ?? string.Empty,
            EventData = reader.GetValue<string>(FieldNames.fEventQueueEventData) ?? string.Empty,
            ReportId = reader.GetValue<string>(FieldNames.fEventQueueReportCode) ?? string.Empty,
            Status = (QueuedEventStatus)reader.GetValue<int>(FieldNames.fEventQueueStatus),
            QueuedAt = reader.GetValue<DateTime>(FieldNames.fEventQueueQueuedDate),
            ProcessedAt = reader.GetValue<DateTime?>(FieldNames.fEventQueueProcessedDate),
            AttemptCount = reader.GetValue<int>(FieldNames.fEventQueueAttemptCount),
            LastError = reader.GetValue<string>(FieldNames.fEventQueueLastError),
            Priority = EventPriority.FromId(reader.GetValue<int>(FieldNames.fEventQueuePriority)),
            TargetSystem = reader.GetValue<string>(FieldNames.fEventQueueTargetSystem),
            QueuedBy = reader.GetValue<string>(FieldNames.fEventQueueQueuedBy)
        };
    }

    /// <summary>
    /// Maps SqlDataReader to SMSOrganizationalUser entity
    /// </summary>
    public static SMSOrganizationalUser MapToSMSOrganizationalUser(SqlDataReader reader)
    {
        try
        {
            SMSOrganizationalUserID userId = reader.GetValue<string>(FieldNames.fSMSOrganizationalUserCode);
            SMSOrganizationalUser orgUser = new SMSOrganizationalUser(userId);
            var createdDate = reader.GetDateTime(FieldNames.fCreatedDate);
            orgUser.Code = reader.GetValue<string>(FieldNames.fSMSOrganizationalUserCode);
            orgUser.FirstName = FirstName.Create(reader.GetValue<string>(FieldNames.fSMSOrganizationalUserFirstName)).Value;
            orgUser.LastName = LastName.Create(reader.GetValue<string>(FieldNames.fSMSOrganizationalUserLastName)).Value;
            orgUser.UserName = UserName.Create(reader.GetValue<string>(FieldNames.fSMSOrganizationalUserUserName)).Value;
            orgUser.Password = Password.FromHash(reader.GetValue<string>(FieldNames.fSMSOrganizationalUserPassword), createdDate);

            var orgUserCompanyValue = reader.HasColumn(FieldNames.fSMSUserCompany)
                ? (reader.GetValue<string>(FieldNames.fSMSUserCompany) ?? string.Empty)
                : string.Empty;
            var resolvedOrgUserCompany = SMSCompany.FromValue(orgUserCompanyValue) ?? SMSCompany.FromCompany(orgUserCompanyValue);
            orgUser.Company = resolvedOrgUserCompany?.Company ?? orgUserCompanyValue;
            var orgUserOrganizationValue = reader.HasColumn(FieldNames.fSMSUserOrganization)
                ? (reader.GetValue<string>(FieldNames.fSMSUserOrganization) ?? string.Empty)
                : string.Empty;
            var resolvedOrgUserOrganization = SMSOrganization.FromValue(orgUserOrganizationValue) ?? SMSOrganization.FromName(orgUserOrganizationValue);
            orgUser.Organization = resolvedOrgUserOrganization?.Name ?? orgUserOrganizationValue;

            var orgUserTitleValue = reader.HasColumn(FieldNames.fSMSUserTitle)
                ? (reader.GetValue<string>(FieldNames.fSMSUserTitle) ?? string.Empty)
                : string.Empty;
            var resolvedOrgUserTitle = SMSJobTitle.FromValue(orgUserTitleValue) ?? SMSJobTitle.FromName(orgUserTitleValue);
            orgUser.Title = resolvedOrgUserTitle?.Title ?? orgUserTitleValue;
            orgUser.JobFunction = reader.HasColumn(FieldNames.fSMSUserJobFunction)
                ? (reader.GetValue<string>(FieldNames.fSMSUserJobFunction) ?? string.Empty)
                : string.Empty;

            

            orgUser.OrganizationLevel = SMSOrganizationalLevel.FromValue(reader.GetValue<string>(FieldNames.fSMSOrganizationalUserOrganizationLevel));
            orgUser.AuthorityLevel = orgUser.OrganizationLevel.AuthorityLevel;
            orgUser.RiskApprovalAuthority = orgUser.OrganizationLevel.Value;

            orgUser.UserRole = new SMSUserRole(new SMSUserRoleID(reader.GetValue<string>(FieldNames.fSMSUserRoleCode)));
            

            if (reader.HasColumn(FieldNames.fSMSOrganizationalUserRiskApprovalAuthority))
            {
                orgUser.RiskApprovalAuthority = reader.GetValue<string>(FieldNames.fSMSOrganizationalUserRiskApprovalAuthority);
            }

            orgUser.IsActive = reader.GetBoolean(FieldNames.fSMSOrganizationalUserIsActive);
            orgUser.LastLoginDate = reader.IsDBNull(FieldNames.fSMSOrganizationalUserLastLoginDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fSMSOrganizationalUserLastLoginDate);
            
            // ?? Two-Factor Authentication Properties
            orgUser.TwoFactorSecretKey = reader.GetValue<string>(FieldNames.fSMSOrganizationalUserTwoFactorSecretKey);
            orgUser.TwoFactorEnabled = reader.IsDBNull(FieldNames.fSMSOrganizationalUserTwoFactorEnabled) ? false : reader.GetBoolean(FieldNames.fSMSOrganizationalUserTwoFactorEnabled);
            orgUser.BackupCodes = reader.GetValue<string>(FieldNames.fSMSOrganizationalUserBackupCodes);
            orgUser.TwoFactorSetupDate = reader.IsDBNull(FieldNames.fSMSOrganizationalUserTwoFactorSetupDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fSMSOrganizationalUserTwoFactorSetupDate);
            orgUser.FailedTwoFactorAttempts = reader.IsDBNull(FieldNames.fSMSOrganizationalUserFailedTwoFactorAttempts) ? 0 : reader.GetInt32(FieldNames.fSMSOrganizationalUserFailedTwoFactorAttempts);
            orgUser.TwoFactorLockedUntil = reader.IsDBNull(FieldNames.fSMSOrganizationalUserTwoFactorLockedUntil) ? (DateTime?)null : reader.GetDateTime(FieldNames.fSMSOrganizationalUserTwoFactorLockedUntil);
            
            orgUser.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy);
            orgUser.CreatedDate = createdDate;
            orgUser.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
            orgUser.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fUpdatedDate);

            return orgUser;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Error mapping SqlDataReader to SMSOrganizationalUser: {ex.Message}", ex);
        }
    }
    /// <summary>
    /// Maps SqlDataReader to SMSUserRole entity
    /// </summary>
    public static SMSUserRole MapToSMSUserRole(SqlDataReader reader)
    {
        SMSUserRoleID userRoleId = new(reader.GetValue<string>(FieldNames.fSMSRoleCode) ?? string.Empty);
        SMSUserRole userRole = new(userRoleId);

        userRole.Code = reader.GetValue<string>(FieldNames.fSMSRoleCode) ?? string.Empty;
        userRole.Name = reader.GetValue<string>(FieldNames.fSMSUserRoleName);

        return userRole;
    }

    /// <summary>
    /// Maps SqlDataReader to SMSUserRolePermission entity
    /// </summary>
    public static SMSUserRolePermission MapToSMSUserRolePermission(SqlDataReader reader)
    {
        SMSUserRolePermissionID permissionId = new(reader.GetValue<string>(FieldNames.fSMSUserRolePermissionCode));
        SMSUserRolePermission permission = new(permissionId);

        permission.Code = reader.GetValue<string>(FieldNames.fSMSUserRolePermissionCode) ?? string.Empty;
        permission.SMSUserRoleCode = reader.GetValue<string>(FieldNames.fSMSUserRolePermissionSMSUserRoleCode);
        permission.SMSModule = reader.GetValue<string>(FieldNames.fSMSUserRolePermissionModule);
        permission.Create = reader.GetValue<bool>(FieldNames.fSMSUserRolePermissionCreate);
        permission.Read = reader.GetValue<bool>(FieldNames.fSMSUserRolePermissionRead);
        permission.Update = reader.GetValue<bool>(FieldNames.fSMSUserRolePermissionUpdate);
        permission.Delete = reader.GetValue<bool>(FieldNames.fSMSUserRolePermissionDelete);

        return permission;
    }
    /// <summary>
    /// Maps SqlDataReader to SMSStakeholderUser entity
    /// </summary>
    public static SMSStakeholderUser MapToSMSStakeholderUser(SqlDataReader reader)
    {
        try
        {
            SMSStakeholderUserID stakeholderid = new SMSStakeholderUserID(reader.GetValue<string>(FieldNames.fSMSStakeholderUserCode));
            SMSStakeholderUser stakeholderuser = new SMSStakeholderUser(stakeholderid);
            // Extract database values
            FirstName firstName = FirstName.Create(reader.GetValue<string>(FieldNames.fSMSStakeholderUserFirstName)).Value;
            LastName lastName = LastName.Create(reader.GetValue<string>(FieldNames.fSMSStakeholderUserLastName)).Value;
            UserName userName = UserName.Create(reader.GetValue<string>(FieldNames.fSMSStakeholderUserUserName)).Value;
            Password password = Password.FromHash(reader.GetValue<string>(FieldNames.fSMSStakeholderUserPassword), reader.GetDateTime(FieldNames.fCreatedDate));
            stakeholderuser.Code = reader.GetValue<string>(FieldNames.fSMSStakeholderUserCode);
            stakeholderuser.FirstName = firstName;
            stakeholderuser.LastName = lastName;
            stakeholderuser.UserName = userName;
            stakeholderuser.Password = password;

            var stakeholderType = reader.HasColumn(FieldNames.fSMSStakeholderUserStakeholderTypeCode)
                ? (reader.GetValue<string>(FieldNames.fSMSStakeholderUserStakeholderTypeCode) ?? string.Empty)
                : (reader.HasColumn(FieldNames.fSMSUserTitle)
                    ? (reader.GetValue<string>(FieldNames.fSMSUserTitle) ?? string.Empty)
                    : string.Empty);

            stakeholderuser.StakeholderType = stakeholderType;
            stakeholderuser.UserRole = new SMSUserRole(new SMSUserRoleID(reader.GetValue<string>(FieldNames.fSMSUserRoleCode)));
            var stakeholderOrganizationValue = reader.GetValue<string>(FieldNames.fSMSStakeholderUserOrganization) ?? string.Empty;
            var resolvedStakeholderOrganization = SMSOrganization.FromValue(stakeholderOrganizationValue) ?? SMSOrganization.FromName(stakeholderOrganizationValue);
            stakeholderuser.Organization = resolvedStakeholderOrganization?.Name ?? stakeholderOrganizationValue;

            var stakeholderCompanyValue = reader.HasColumn(FieldNames.fSMSUserCompany)
                ? (reader.GetValue<string>(FieldNames.fSMSUserCompany) ?? string.Empty)
                : string.Empty;
            var resolvedStakeholderCompany = SMSCompany.FromValue(stakeholderCompanyValue) ?? SMSCompany.FromCompany(stakeholderCompanyValue);
            stakeholderuser.Company = resolvedStakeholderCompany?.Company ?? stakeholderCompanyValue;
            var stakeholderTitleValue = reader.HasColumn(FieldNames.fSMSUserTitle)
                ? (reader.GetValue<string>(FieldNames.fSMSUserTitle) ?? stakeholderType)
                : stakeholderType;
            var resolvedStakeholderTitle = SMSJobTitle.FromValue(stakeholderTitleValue) ?? SMSJobTitle.FromName(stakeholderTitleValue);
            stakeholderuser.Title = resolvedStakeholderTitle?.Title ?? stakeholderTitleValue;
            stakeholderuser.JobFunction = reader.HasColumn(FieldNames.fSMSUserJobFunction) ? (reader.GetValue<string>(FieldNames.fSMSUserJobFunction) ?? string.Empty) : string.Empty;

            var smsUserRole = reader.GetValue<string>(FieldNames.fSMSUserRoleCode);
            stakeholderuser.IsActive = reader.GetBoolean(FieldNames.fSMSStakeholderUserIsActive);
            stakeholderuser.LastLoginDate = reader.IsDBNull(FieldNames.fSMSStakeholderUserLastLoginDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fSMSStakeholderUserLastLoginDate);
            stakeholderuser.IsPOPEmployee = reader.GetBoolean(FieldNames.fSMSStakeholderIsPOPEmployee);
            
            // ?? Two-Factor Authentication Properties
            stakeholderuser.TwoFactorSecretKey = reader.GetValue<string>(FieldNames.fSMSStakeholderUserTwoFactorSecretKey);
            stakeholderuser.TwoFactorEnabled = reader.IsDBNull(FieldNames.fSMSStakeholderUserTwoFactorEnabled) ? false : reader.GetBoolean(FieldNames.fSMSStakeholderUserTwoFactorEnabled);
            stakeholderuser.BackupCodes = reader.GetValue<string>(FieldNames.fSMSStakeholderUserBackupCodes);
            stakeholderuser.TwoFactorSetupDate = reader.IsDBNull(FieldNames.fSMSStakeholderUserTwoFactorSetupDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fSMSStakeholderUserTwoFactorSetupDate);
            stakeholderuser.FailedTwoFactorAttempts = reader.IsDBNull(FieldNames.fSMSStakeholderUserFailedTwoFactorAttempts) ? 0 : reader.GetInt32(FieldNames.fSMSStakeholderUserFailedTwoFactorAttempts);
            stakeholderuser.TwoFactorLockedUntil = reader.IsDBNull(FieldNames.fSMSStakeholderUserTwoFactorLockedUntil) ? (DateTime?)null : reader.GetDateTime(FieldNames.fSMSStakeholderUserTwoFactorLockedUntil);
            
            stakeholderuser.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy);
            stakeholderuser.CreatedDate = reader.GetDateTime(FieldNames.fCreatedDate);

            return stakeholderuser;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Error mapping SqlDataReader to SMSStakeholderUser: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Maps SqlDataReader to SMSStakeholderUserTitle smart-enum value.
    /// </summary>
    public static SMSStakeholderUserTitle MapToSMSStakeholderUserTitle(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fSMSStakeholderUserTitleCode);
        var name = reader.GetValue<string>(FieldNames.fSMSStakeholderUserTitleName);
        var description = reader.HasColumn(FieldNames.fSMSStakeholderUserTitleDescription)
            ? reader.GetValue<string>(FieldNames.fSMSStakeholderUserTitleDescription)
            : string.Empty;

        return SMSStakeholderUserTitle.Create(code, name, description);
    }

    /// <summary>
    /// Maps SqlDataReader to SMSJobTitle smart-enum value.
    /// </summary>
    public static SMSJobTitle MapToSMSJobTitle(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fSMSJobTitleCode);
        var name = reader.GetValue<string>(FieldNames.fSMSJobTitleName);

        return SMSJobTitle.Create(code, name);
    }

    /// <summary>
    /// Maps SqlDataReader to SMSOrganization smart-enum value (without responsibilities).
    /// </summary>
    public static SMSOrganization MapToSMSOrganization(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fSMSOrganizationCode);
        var name = reader.GetValue<string>(FieldNames.fSMSOrganizationName);
        var description = reader.HasColumn(FieldNames.fSMSOrganizationDescription)
            ? reader.GetValue<string>(FieldNames.fSMSOrganizationDescription)
            : string.Empty;

        return SMSOrganization.Create(code, name, description, Array.Empty<string>());
    }

    /// <summary>
    /// Maps SqlDataReader to SMSCompany smart-enum value.
    /// </summary>
    public static SMSCompany MapToSMSCompany(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fSMSCompanyCode);
        var stakeholderGroup = reader.HasColumn(FieldNames.fSMSCompanyStakeholderGroup)
            ? reader.GetValue<string>(FieldNames.fSMSCompanyStakeholderGroup)
            : string.Empty;
        var company = reader.HasColumn(FieldNames.fSMSCompanyName)
            ? reader.GetValue<string>(FieldNames.fSMSCompanyName)
            : (reader.HasColumn(FieldNames.fSMSCompanyCompany)
                ? reader.GetValue<string>(FieldNames.fSMSCompanyCompany)
                : string.Empty);
        var contactName = reader.HasColumn(FieldNames.fSMSCompanyContactName)
            ? reader.GetValue<string>(FieldNames.fSMSCompanyContactName)
            : (reader.HasColumn(FieldNames.fSMSCompanyName)
                ? reader.GetValue<string>(FieldNames.fSMSCompanyName)
                : string.Empty);
        var title = reader.HasColumn(FieldNames.fSMSCompanyTitle)
            ? reader.GetValue<string>(FieldNames.fSMSCompanyTitle)
            : string.Empty;
        var serviceProvided = reader.HasColumn(FieldNames.fSMSCompanyServiceProvided)
            ? reader.GetValue<string>(FieldNames.fSMSCompanyServiceProvided)
            : (reader.HasColumn(FieldNames.fSMSCompanyDescription)
                ? reader.GetValue<string>(FieldNames.fSMSCompanyDescription)
                : string.Empty);
        var email = reader.HasColumn(FieldNames.fSMSCompanyContactEmail)
            ? reader.GetValue<string>(FieldNames.fSMSCompanyContactEmail)
            : (reader.HasColumn(FieldNames.fSMSCompanyEmail)
                ? reader.GetValue<string>(FieldNames.fSMSCompanyEmail)
                : string.Empty);
        var phone = reader.HasColumn(FieldNames.fSMSCompanyContactPhone)
            ? reader.GetValue<string>(FieldNames.fSMSCompanyContactPhone)
            : (reader.HasColumn(FieldNames.fSMSCompanyPhone)
                ? reader.GetValue<string>(FieldNames.fSMSCompanyPhone)
                : string.Empty);
        var portRep = reader.HasColumn(FieldNames.fSMSCompanyInternalRepresentative)
            ? reader.GetValue<string>(FieldNames.fSMSCompanyInternalRepresentative)
            : (reader.HasColumn(FieldNames.fSMSCompanyPortRep)
                ? reader.GetValue<string>(FieldNames.fSMSCompanyPortRep)
                : string.Empty);

        return SMSCompany.Create(code, stakeholderGroup, company, contactName, title, serviceProvided, email, phone, portRep);
    }

    /// <summary>
    /// Maps SqlDataReader to AirportSharedDataset entity using updated field names
    /// </summary>
    public static AirportSharedDataset MapToAirportSharedDataset(SqlDataReader reader)
    {
        AirportSharedDatasetID datasetID = new(reader.GetValue<string>(FieldNames.fAirportSharedDatasetCode).ToString());
        AirportSharedDataset dataset = new(datasetID);

        dataset.Code = reader.GetValue<string>(FieldNames.fAirportSharedDatasetCode) ?? string.Empty;
        dataset.ReportCode = reader.GetValue<string>(FieldNames.fAirportSharedDatasetReportCode).ToString();
        dataset.HazardCode = reader.GetValue<string>(FieldNames.fAirportSharedDatasetHazardCode);
        dataset.PrivateNarrative = reader.GetValue<string>(FieldNames.fPrivateNarrative);
        dataset.SharedNarrative = reader.GetValue<string>(FieldNames.fSharedNarrative);
        dataset.LocationArea = reader.GetValue<string>(FieldNames.fLocationArea);
        dataset.LocationSubArea = reader.GetValue<string>(FieldNames.fLocationSubArea);
        dataset.LocationOther = reader.GetValue<string>(FieldNames.fLocationOther);
        dataset.Weather = reader.GetValue<string>(FieldNames.fWeather);
        dataset.TriggeringEvent = reader.GetValue<string>(FieldNames.fTriggeringEvent);
        dataset.AircraftInvolved = reader.GetValue<bool>(FieldNames.fAircraftInvolved);
        dataset.PoweredEquipmentInvolved = reader.GetValue<bool>(FieldNames.fPoweredEquipmentInvolved);
        dataset.NonPoweredEquipmentInvolved = reader.GetValue<bool>(FieldNames.fNonPoweredEquipmentInvolved);
        dataset.PedestrianInvolved = reader.GetValue<bool>(FieldNames.fPedestrianInvolved);
        dataset.OtherInvolved = reader.GetValue<bool>(FieldNames.fOtherInvolved);
        dataset.OtherDescription = reader.GetValue<string>(FieldNames.fOtherDescription);
        dataset.PropertyDamage = reader.GetValue<bool>(FieldNames.fPropertyDamage);
        dataset.PropertyDamageComments = reader.GetValue<string>(FieldNames.fPropertyDamageComments);
        dataset.PersonalInjury = reader.GetValue<bool>(FieldNames.fPersonalInjury);
        dataset.PersonalInjuryComments = reader.GetValue<string>(FieldNames.fPersonalInjuryComments);
        dataset.Fatality = reader.GetValue<bool>(FieldNames.fFatality);
        dataset.FatalityComments = reader.GetValue<string>(FieldNames.fFatalityComments);
        dataset.OtherIssues = reader.GetValue<bool>(FieldNames.fOtherIssues);
        dataset.OtherIssuesDescription = reader.GetValue<string>(FieldNames.fOtherIssuesDescription);
        dataset.AirlineCompanyOperator = reader.GetValue<string>(FieldNames.fAirlineCompanyOperator);
        dataset.OperatorsAuthorized = reader.GetValue<string>(FieldNames.fOperatorsAuthorized);
        dataset.FlightDelay = reader.GetValue<string>(FieldNames.fFlightDelay);
        dataset.FlightDelayDetails = reader.GetValue<string>(FieldNames.fFlightDelayDetails);
        dataset.EquipmentRemovedFromService = reader.GetValue<string>(FieldNames.fEquipmentRemovedFromService);
        dataset.EquipmentRemovalDetails = reader.GetValue<string>(FieldNames.fEquipmentRemovalDetails);
        dataset.PoliceReport = reader.GetValue<string>(FieldNames.fPoliceReport);
        dataset.PoliceReportDetails = reader.GetValue<string>(FieldNames.fPoliceReportDetails);
        dataset.ContributingFactors = reader.GetValue<string>(FieldNames.fContributingFactors);
        dataset.FactorsOtherDescription = reader.GetValue<string>(FieldNames.fFactorsOtherDescription);

        return dataset;
    }

    /// <summary>
    /// Maps SqlDataReader to Hazard entity
    /// NOTE: This mapper only handles basic Hazard data from tbld_Hazards
    /// HazardLocation must be populated separately via Application Service layer
    /// </summary>
    public static Hazard MapToHazard(SqlDataReader reader)
    {
        HazardID hazardID = new(reader.GetValue<string>(FieldNames.fHazardCode));
        Hazard hazard = new(hazardID);

        // Core properties - Basic mapping from tbld_Hazards
        hazard.Code = reader.GetValue<string>(FieldNames.fHazardCode) ?? string.Empty;
        hazard.Name = reader.GetValue<string>(FieldNames.fHazardName);
        hazard.IsInitialHazard = reader.GetValue<bool>(FieldNames.fIsInitialHazard);
        hazard.HazardTitle = reader.GetValue<string>(FieldNames.fHazardTitle);
        hazard.Description = reader.GetValue<string>(FieldNames.fHazardDescription) ?? string.Empty;
        hazard.HazardCategory = reader.GetValue<string>(FieldNames.fHazardCategory);
        hazard.HazardType = reader.GetValue<string>(FieldNames.fHazardType) ?? string.Empty;
        hazard.ReportCode = reader.GetValue<string>(FieldNames.fHazardReportCode) ?? string.Empty;
        
        hazard.InitialRiskMatrixCode = reader.GetValue<string>(FieldNames.fHazardInitialRiskMatrixCode);
        var initialaverageScore = reader.IsDBNull(FieldNames.fHazardInitialAverageScore) ? (decimal?)null : reader.GetDecimal(FieldNames.fHazardInitialAverageScore);
        hazard.InitialAverageScore = initialaverageScore ?? 0;

        hazard.ResidualRiskMatrixCode = reader.GetValue<string>(FieldNames.fHazardResidualRiskMatrixCode);
        var residualaverageScore = reader.IsDBNull(FieldNames.fHazardResidualAverageScore) ? (decimal?)null : reader.GetDecimal(FieldNames.fHazardResidualAverageScore);
        hazard.ResidualAverageScore = residualaverageScore ?? 0;
        
        hazard.HazardRiskLevel = RiskLevel.FromValue(reader.GetValue<string>(FieldNames.fHazardRiskLevel)) ?? RiskLevel.Unkonwn;

        try
        {
            // Enhanced Classification Fields

            
            // Risk Level
            //hazard.HazardRiskLevel = RiskLevel.FromValue(reader.GetValue<string>(FieldNames.fHazardRiskLevel).Trim())?? RiskLevel.Unkonwn;
            //hazard.HazardRiskLevel = RiskLevel.FromValue(reader.GetValue<string>(FieldNames.fHazardRiskLevel)?.Trim()) ?? RiskLevel.Unkonwn;
            //// Step 3 Risk Analysis Fields
            //var worstCredibleOutcome = reader.GetValue<string>(FieldNames.fHazardInitialWorstCredibleOutcome);
            //if (!string.IsNullOrEmpty(worstCredibleOutcome))
            //{
            //    hazard.InitialWorstCredibleOutcome = worstCredibleOutcome;
            //}

            //var rootCause = reader.GetValue<string>(FieldNames.fHazardInitialRootCause);
            //if (!string.IsNullOrEmpty(rootCause))
            //{
            //    hazard.InitialRootCause = rootCause;
            //}
            //// Step 5 Risk Analysis Fields
            //worstCredibleOutcome = reader.GetValue<string>(FieldNames.fH);
            //if (!string.IsNullOrEmpty(worstCredibleOutcome))
            //{
            //    hazard.InitialWorstCredibleOutcome = worstCredibleOutcome;
            //}

            //var rootCause = reader.GetValue<string>(FieldNames.fHazardInitialRootCause);
            //if (!string.IsNullOrEmpty(rootCause))
            //{
            //    hazard.InitialRootCause = rootCause;
            //}
            // Investigation Properties
            //var requiresInvestigation = reader.IsDBNull(FieldNames.fHazardRequiresInvestigation) ? false : reader.GetBoolean(FieldNames.fHazardRequiresInvestigation);
            //hazard.RequiresInvestigation = requiresInvestigation;

            //var investigationNotes = reader.GetValue<string>(FieldNames.fHazardInvestigationNotes);
            //if (!string.IsNullOrEmpty(investigationNotes))
            //{
            //    hazard.InvestigationNotes = investigationNotes;
            //}

            // Additional Properties

            //var locationArea = reader.GetValue<string>(FieldNames.fHazardLocationArea);
            //if (!string.IsNullOrEmpty(locationArea))
            //{
            //    hazard.LocationArea = locationArea;
            //}

            //var locationSubArea = reader.GetValue<string>(FieldNames.fHazardLocationSubArea);
            //if (!string.IsNullOrEmpty(locationSubArea))
            //{
            //    hazard.LocationSubArea = locationSubArea;
            //}

            // 5M Component (Smart Enum)

        }
        catch (Exception)
        {
            // Enhanced fields might not exist in older database schemas
            // Continue with basic mapping - enhanced fields will have default values
        }
        hazard.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        hazard.CreatedDate = reader.GetValue<DateTime>(FieldNames.fCreatedDate);
        hazard.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        hazard.UpdatedDate = reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);
        return hazard;
    }

    /// <summary>
    /// Maps SqlDataReader to HazardLocation entity
    /// </summary>
    public static HazardLocation MapToHazardLocation(SqlDataReader reader)
    {
        var hazardLocationCode = reader.GetValue<string>(FieldNames.fHazardLocationCode);
        HazardLocationID hazardLocationID = new(hazardLocationCode);
        HazardLocation hazardLocation = new(hazardLocationID);

        hazardLocation.Code = hazardLocationCode ?? string.Empty;
        hazardLocation.HazardCode = reader.GetValue<string>(FieldNames.fHazardLocationHazardCode) ?? string.Empty;
        hazardLocation.Latitude = reader.IsDBNull(FieldNames.fHazardLocationLatitude) ? null : reader.GetDecimal(FieldNames.fHazardLocationLatitude);
        hazardLocation.Longitude = reader.IsDBNull(FieldNames.fHazardLocationLongitude) ? null : reader.GetDecimal(FieldNames.fHazardLocationLongitude);
        hazardLocation.Description = reader.GetValue<string>(FieldNames.fHazardLocationDescription);
        hazardLocation.IsValidated = reader.GetValue<bool>(FieldNames.fHazardLocationIsValidated);

        return hazardLocation;
    }

    /// <summary>
    /// Maps SqlDataReader to Report entity
    /// </summary>
    public static Report MapToReport(SqlDataReader reader)
    {
        ReportID reportID = new(reader.GetValue<string>(FieldNames.fReportCode).ToString());
        Report report = new(reportID);

        report.Code = reader.GetValue<string>(FieldNames.fReportCode) ?? string.Empty;
        report.Name = reader.GetValue<string>(FieldNames.fReportName);

        report.IncidentDateTime = reader.GetValue<DateTime>(FieldNames.fReportIncidentDateTime);
        report.SubmittedBy = reader.GetValue<string>(FieldNames.fSubmittedBy);
        report.SubmittedDate = reader.GetValue<DateTime>(FieldNames.fSubmittedDate);
        report.SubmittingDepartment = reader.GetValue<string>(FieldNames.fSubmittingDepartment);
        report.SubmittingDepartmentJobFunction = reader.GetValue<string>(FieldNames.fSubmittingDepartmentJobFunction);
        report.IsAnonymous = reader.GetValue<bool>(FieldNames.fReportIsAnonymous);  
        report.ReportContactName = reader.GetValue<string>(FieldNames.fReportContactName);
        report.ReportContactCell = reader.GetValue<string>(FieldNames.fReportContactCell);
        report.ReportContactEmail = reader.GetValue<string>(FieldNames.fReportContactEmail);
        report.ReportContactCompany = reader.GetValue<string>(FieldNames.fReportContactCompany);
        report.Description = reader.GetValue<string>(FieldNames.fReportDescription);
        var reportStatusValue = reader.GetValue<string>(FieldNames.fReportStatus);
        if (string.Equals(reportStatusValue, "Active", StringComparison.OrdinalIgnoreCase))
        {
            reportStatusValue = ReportStatus.Created.Value;
        }

        report.Status = ReportStatus.FromValue(reportStatusValue);
        report.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        report.CreatedDate = reader.GetValue<DateTime>(FieldNames.fCreatedDate);
        report.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        report.UpdatedDate = reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return report;
    }

    /// <summary>
    /// Maps SqlDataReader to Investigation entity with enhanced properties
    /// </summary>
    public static Investigation MapToInvestigation(SqlDataReader reader)
    {
        InvestigationID investigationId = new InvestigationID(reader.GetValue<string>(FieldNames.fInvestigationCode));
        Investigation investigation = new Investigation(investigationId);

        // Map basic properties using reflection to access private setters
        var investigationType = typeof(Investigation);

        // Core properties
        investigation.Code = reader.GetValue<string>(FieldNames.fInvestigationCode);
        investigation.ReportCode = reader.GetValue<string>(FieldNames.fInvestigationReportCode);
        investigation.HazardCode = reader.GetValue<string>(FieldNames.fInvestigationHazardCode);
        investigation.InvestigationNotes = reader.GetValue<string>(FieldNames.fInvestigationNotes);

        // Management properties
        investigation.AssignedInvestigatorId = reader.GetValue<string>(FieldNames.fInvestigationAssignedInvestigatorId) ?? string.Empty;

        investigation.Status = InvestigationStatus.FromValue(reader.GetValue<string>(FieldNames.fInvestigationStatus));

        investigation.CompletedDate = reader.GetValue<DateTime?>(FieldNames.fInvestigationCompletedDate);
        investigation.InvestigationPlan = reader.GetValue<string>(FieldNames.fInvestigationPlan);
        investigation.InvestigationObjectives = reader.GetValue<string>(FieldNames.fInvestigationObjectives);

        // Decision properties
        investigation.DecisionType = reader.GetValue<string>(FieldNames.fInvestigationDecisionType);
        investigation.DecisionRationale = reader.GetValue<string>(FieldNames.fInvestigationDecisionRationale);
        investigation.DecisionMaker = reader.GetValue<string>(FieldNames.fInvestigationDecisionMaker);
        investigation.DecisionDate = reader.GetValue<DateTime?>(FieldNames.fInvestigationDecisionDate);
        investigation.NextSteps = reader.GetValue<string>(FieldNames.fInvestigationNextSteps);
        investigation.ReferralDetails = reader.GetValue<string>(FieldNames.fInvestigationReferralDetails);

        // Audit properties
        investigation.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        investigation.CreatedDate = reader.GetValue<DateTime>(FieldNames.fCreatedDate);
        investigation.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        investigation.UpdatedDate = reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return investigation;
    }

    /// <summary>
    /// Maps SqlDataReader to Interview entity with enhanced properties
    /// </summary>
    public static Interview MapToInterview(SqlDataReader reader)
    {
        var interviewId = new InterviewID(reader.GetValue<string>(FieldNames.fInterviewCode));
        var interview = new Interview(interviewId);

        // Core properties
        interview.Code = reader.GetValue<string>(FieldNames.fInterviewCode);
        interview.InvestigationCode = reader.GetValue<string>(FieldNames.fInterviewInvestigationCode);
        interview.SMSInvestigatorCode = reader.GetValue<string>(FieldNames.fInterviewSMSInvestigatorCode);

        // Interview details
        interview.PersonInterviewed = reader.GetValue<string>(FieldNames.fInterviewPersonInterviewed) ?? string.Empty;
        interview.PersonInterviewedRole = reader.GetValue<string>(FieldNames.fInterviewPersonRole);
        interview.PersonInterviewedDepartment = reader.GetValue<string>(FieldNames.fInterviewPersonDepartment);
        interview.PersonInterviewedNotes = reader.GetValue<string>(FieldNames.fInterviewPersonInterviewedNotes);
        interview.InvestigatorNotes = reader.GetValue<string>(FieldNames.fInterviewInvestigatorNotes);

        // Status and scheduling
        var statusValue = reader.GetValue<string>(FieldNames.fInterviewStatus);
        interview.Status = InterviewStatus.FromValue(statusValue) ?? InterviewStatus.InterviewScheduled;

        interview.InterviewDate = reader.GetValue<DateTime?>(FieldNames.fInterviewDate);
        interview.DurationMinutes = reader.GetValue<int?>(FieldNames.fInterviewDurationMinutes);
        interview.InterviewLocation = reader.GetValue<string>(FieldNames.fInterviewLocation);

        var typeValue = reader.GetValue<string>(FieldNames.fInterviewType);
        interview.Type = InterviewType.FromValue(typeValue) ?? InterviewType.Witness;

        interview.IsConfidential = reader.GetValue<bool>(FieldNames.fInterviewIsConfidential);

        // Preparation and results
        interview.PreparationNotes = reader.GetValue<string>(FieldNames.fInterviewPreparationNotes);
        interview.QuestionsToAsk = reader.GetValue<string>(FieldNames.fInterviewQuestionsToAsk);
        interview.BackgroundInformation = reader.GetValue<string>(FieldNames.fInterviewBackgroundInformation);
        interview.KeyFindings = reader.GetValue<string>(FieldNames.fInterviewKeyFindings);
        interview.FollowUpRequired = reader.GetValue<string>(FieldNames.fInterviewFollowUpRequired);
        interview.AdditionalWitnesses = reader.GetValue<string>(FieldNames.fInterviewAdditionalWitnesses);
        interview.CompletedDate = reader.GetValue<DateTime?>(FieldNames.fInterviewCompletedDate);

        // Audit properties
        interview.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        interview.CreatedDate = reader.GetValue<DateTime>(FieldNames.fCreatedDate);
        interview.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        interview.UpdatedDate = reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return interview;
    }

    /// <summary>
    /// Maps SqlDataReader to RiskAnalysis entity
    /// </summary>
    public static RiskAnalysis MapToRiskAnalysis(SqlDataReader reader)
    {
        RiskAnalysisID riskAnalysisID = new(reader.GetValue<string>(FieldNames.fRiskAnalysisCode).ToString());
        RiskAnalysis riskAnalysis = new(riskAnalysisID);

        riskAnalysis.Code = reader.GetValue<string>(FieldNames.fRiskAnalysisCode);
        var assessmentTypeValue = reader.GetValue<string>(FieldNames.fRiskAnalysisType);
        if (!string.IsNullOrEmpty(assessmentTypeValue))
        {
            riskAnalysis.AssessmentType = RiskAnalysisType.FromValue(assessmentTypeValue) ?? RiskAnalysisType.Initial;
        }
        riskAnalysis.HazardCode = reader.GetValue<string>(FieldNames.fRiskAnalysisHazardCode);
        riskAnalysis.RiskAssessmentCode = reader.GetValue<string>(FieldNames.fRiskAnalysisRiskAssessmentCode);
        riskAnalysis.InitialWorstCredibleOutcome = reader.GetValue<string>(FieldNames.fRiskAnalysisInitialWorstCredibleOutcome);
        riskAnalysis.InitialRootCause = reader.GetValue<string>(FieldNames.fRiskAnalysisInitialRootCause);
        riskAnalysis.InitialAdditionalComments = reader.GetValue<string>(FieldNames.fRiskAnalysisInitialAdditionalComments);

        riskAnalysis.ResidualWorstCredibleOutcome = reader.GetValue<string>(FieldNames.fRiskAnalysisResidualWorstCredibleOutcome);
        riskAnalysis.ResidualRootCause = reader.GetValue<string>(FieldNames.fRiskAnalysisResidualRootCause);
        riskAnalysis.ResidualAdditionalComments = reader.GetValue<string>(FieldNames.fRiskAnalysisResidualAdditionalComments);

        riskAnalysis.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        riskAnalysis.CreatedDate = reader.GetValue<DateTime>(FieldNames.fCreatedDate);
        riskAnalysis.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        riskAnalysis.UpdatedDate = reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);



        return riskAnalysis;
    }

    /// <summary>
    /// Maps SqlDataReader to RiskAssessment entity - UPDATED FOR SMARTENUM SUPPORT
    /// Following the preferred pattern: direct field mapping with GetValue<T>
    /// </summary>
    public static RiskAssessment MapToRiskAssessment(SqlDataReader reader)
    {
        // Clean pattern: Direct field extraction and entity creation
        var code = reader.GetValue<string>(FieldNames.fRiskAssessmentCode);
        var riskAssessmentId = new RiskAssessmentID(code);
        var riskAssessment = new RiskAssessment(riskAssessmentId);

        // SIMPLIFIED: Direct property assignment - NO REFLECTION!
        riskAssessment.Name = reader.GetValue<string>(FieldNames.fRiskAssessmentName);
        riskAssessment.Description = reader.GetValue<string>(FieldNames.fRiskAssessmentDescription);
        riskAssessment.HazardCode = reader.GetValue<string>(FieldNames.fRiskAssessmentHazardCode);
        riskAssessment.Code = code;

        // SmartEnum parsing for AssessmentType
        var assessmentTypeValue = reader.GetValue<string>(FieldNames.fRiskAssessmentType);
        if (!string.IsNullOrEmpty(assessmentTypeValue))
        {
            riskAssessment.AssessmentType = RiskAssessmentType.FromValue(assessmentTypeValue) ?? RiskAssessmentType.Technical;
        }

        // SmartEnum parsing for Status
        var statusValue = reader.GetValue<string>(FieldNames.fRiskAssessmentStatus);
        if (!string.IsNullOrEmpty(statusValue))
        {
            riskAssessment.Status = RiskAssessmentStatus.FromValue(statusValue) ?? RiskAssessmentStatus.AssessmentCreate;
        }

        // Direct assignment for simple properties
        var stageValue = reader.GetValue<string>(FieldNames.fRiskAssessmentStage);
        if (!string.IsNullOrEmpty(stageValue))
        {
            riskAssessment.Stage = RiskAssessmentStage.FromValue(stageValue) ?? RiskAssessmentStage.DescribingSystem;
        }
        riskAssessment.LeadAssessorId = reader.GetValue<string>(FieldNames.fRiskAssessmentLeadAssessorId);
        riskAssessment.PrimaryHazardId = reader.GetValue<string>(FieldNames.fRiskAssessmentPrimaryHazardId);

        riskAssessment.ReportCode = reader.GetValue<string>(FieldNames.fRiskAssessmentReportCode);


        
        var categoryValue = reader.GetValue<string>(FieldNames.fRiskAssessmentCategory);
        if (!string.IsNullOrEmpty(categoryValue))
        {
            riskAssessment.RiskAssessmentCategory = RiskAssessmentCategory.FromValue(categoryValue) ?? RiskAssessmentCategory.Technical;
        }

        // Integer fields with null handling
        riskAssessment.CurrentStep = reader.IsDBNull(FieldNames.fRiskAssessmentCurrentStep) ? 1 : reader.GetValue<int>(FieldNames.fRiskAssessmentCurrentStep);

        // DateTime fields with null handling  
        riskAssessment.CompletedDate = reader.IsDBNull(FieldNames.fRiskAssessmentCompletedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fRiskAssessmentCompletedDate);
        riskAssessment.CompletedBy = reader.GetValue<string>(FieldNames.fRiskAssessmentCompletedBy);
        
        // Step 1 - System Description Fields (now with public setters!)
        riskAssessment.SystemDescription = reader.GetValue<string>(FieldNames.fRiskAssessmentSystemDescription) ?? string.Empty;
        riskAssessment.SystemBoundaries = reader.GetValue<string>(FieldNames.fRiskAssessmentSystemBoundaries) ?? string.Empty;
        riskAssessment.SystemPurpose = reader.GetValue<string>(FieldNames.fRiskAssessmentSystemPurpose) ?? string.Empty;

        // 5M Framework Fields - Direct assignment!
        riskAssessment.FiveMPersonnel = reader.GetValue<string>(FieldNames.fRiskAssessmentFiveMPersonnel) ?? string.Empty;
        riskAssessment.FiveMEquipment = reader.GetValue<string>(FieldNames.fRiskAssessmentFiveMEquipment) ?? string.Empty;
        riskAssessment.FiveMProcedures = reader.GetValue<string>(FieldNames.fRiskAssessmentFiveMProcedures) ?? string.Empty;
        riskAssessment.FiveMResources = reader.GetValue<string>(FieldNames.fRiskAssessmentFiveMResources) ?? string.Empty;
        riskAssessment.FiveMPhysicalEnvironment = reader.GetValue<string>(FieldNames.fRiskAssessmentFiveMPhysicalEnvironment) ?? string.Empty;
        riskAssessment.FiveMOperationalEnvironment = reader.GetValue<string>(FieldNames.fRiskAssessmentFiveMOperationalEnvironment) ?? string.Empty;
        riskAssessment.SelectedIndividualStakeholders = reader.GetValue<string>(FieldNames.fRiskAssessmentSelectedIndividualStakeholders) ?? string.Empty;
        riskAssessment.SelectedStakeholderGroups = reader.GetValue<string>(FieldNames.fRiskAssessmentSelectedStakeholderGroups) ?? string.Empty;


        // Step 3 - Risk Analysis Fields


        // Step 4 - Risk Assessment Fields
        riskAssessment.FinalSeverityScore = reader.IsDBNull(FieldNames.fRiskAssessmentFinalSeverityScore) ? null : reader.GetValue<int?>(FieldNames.fRiskAssessmentFinalSeverityScore);
        riskAssessment.FinalLikelihoodScore = reader.IsDBNull(FieldNames.fRiskAssessmentFinalLikelihoodScore) ? null : reader.GetValue<int?>(FieldNames.fRiskAssessmentFinalLikelihoodScore);
        riskAssessment.FinalRiskLevel = reader.GetValue<string>(FieldNames.fRiskAssessmentFinalRiskLevel);
        riskAssessment.AdditionalComments = reader.GetValue<string>(FieldNames.fRiskAssessmentAdditionalComments);  
        // Step 5 - Implementation Fields

        riskAssessment.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy);
        riskAssessment.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fCreatedDate);
        riskAssessment.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        riskAssessment.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);
        
        return riskAssessment;
    }

    /// <summary>
    /// Maps SqlDataReader to Mitigation entity - COMPLETE SCHEMA MAPPING
    /// </summary>
    public static Mitigation MapToMitigation(SqlDataReader reader)
    {
        MitigationID mitigationID = new(reader.GetValue<string>(FieldNames.fMitigationCode).ToString());
        Mitigation mitigation = new(mitigationID);

        // Basic Properties
        mitigation.Code = reader.GetValue<string>(FieldNames.fMitigationCode);
        mitigation.HazardCode = reader.GetValue<string>(FieldNames.fMitigationHazardCode);
        mitigation.Name = reader.GetValue<string>(FieldNames.fMitigationName);
        mitigation.Description = reader.GetValue<string>(FieldNames.fMitigationDescription);
        mitigation.Notes = reader.GetValue<string>(FieldNames.fMitigationNotes);
        mitigation.Type = reader.GetValue<string>(FieldNames.fMitigationType);
        mitigation.Status = MitigationStatus.FromValue(reader.GetValue<string>(FieldNames.fMitigationStatus));
        mitigation.RiskAssessmentCode = reader.GetValue<string>(FieldNames.fMitigationRiskAssessmentCode);
        mitigation.ApprovedBy = reader.GetValue<string>(FieldNames.fMitigationApprovedBy);

        // Date Properties
        mitigation.TargetDate = reader.IsDBNull(FieldNames.fMitigationTargetDate) ? null : reader.GetValue<DateTime?>(FieldNames.fMitigationTargetDate);
        
        // Assignment Properties
        mitigation.AssignedDepartment = reader.GetValue<string>(FieldNames.fMitigationAssignedDepartment);
        mitigation.AssignedTo = reader.GetValue<string>(FieldNames.fMitigationAssignedTo);
        

        // Progress Properties - FIXED: Progress is int (not nullable)
        mitigation.Progress = reader.IsDBNull(FieldNames.fMitigationProgress) ? 0 : reader.GetValue<int>(FieldNames.fMitigationProgress);
        


        // Cost and Resource Properties
        mitigation.EstimatedCost = reader.IsDBNull(FieldNames.fMitigationEstimatedCost) ? null : reader.GetValue<decimal?>(FieldNames.fMitigationEstimatedCost);
        
        mitigation.ResourceRequirements = reader.GetValue<string>(FieldNames.fMitigationResourceRequirements);
        mitigation.EstimatedHours = reader.IsDBNull(FieldNames.fMitigationEstimatedHours) ? null : reader.GetValue<int?>(FieldNames.fMitigationEstimatedHours);
        
       

        // Audit Properties (inherited from BaseAuditableEntity)
        mitigation.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        mitigation.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
        mitigation.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        mitigation.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return mitigation;
    }

    /// <summary>
    /// Maps SqlDataReader to MitigationAssignment entity
    /// </summary>
    public static MitigationAssignment MapToMitigationAssignment(SqlDataReader reader)
    {
        MitigationAssignmentID mitigationAssignmentID = new(reader.GetValue<string>(FieldNames.fMitigationAssignmentCode).ToString());
        MitigationAssignment mitigationAssignment = new(mitigationAssignmentID);

        mitigationAssignment.Code = reader.GetValue<string>(FieldNames.fMitigationAssignmentCode);
        mitigationAssignment.MitigationCode = reader.GetValue<string>(FieldNames.fMitigationAssignmentMitigationCode);
        mitigationAssignment.DepartmentCode = reader.GetValue<string>(FieldNames.fMitigationAssignmentDepartmentCode);

        return mitigationAssignment;
    }

    /// <summary>
    /// Maps SqlDataReader to ReportValidation entity
    /// </summary>
    public static ReportValidation MapToReportValidation(SqlDataReader reader)
    {
        try
        {
            var code = reader.GetValue<string>(FieldNames.fReportValidationCode) ?? string.Empty;
            ReportValidationID reportValidationID = new(code);
            ReportValidation reportValidation = new(reportValidationID);

            reportValidation.Code = code;
            reportValidation.ReportCode = reader.GetValue<string>(FieldNames.fReportValidationReportCode);
            reportValidation.ValidationDecision = reader.GetValue<string>(FieldNames.fReportValidationDecision);
            reportValidation.Status = ReportValidationStatus.FromValue(reader.GetValue<string>(FieldNames.fReportValidationStatus));
            reportValidation.Stage = reader.GetValue<string>(FieldNames.fReportValidationStage);
            reportValidation.ValidationType = reader.GetValue<string>(FieldNames.fReportValidationType);

            var assessmentTypeValue = reader.GetValue<string>(FieldNames.fReportValidationType);
            if (!string.IsNullOrEmpty(assessmentTypeValue))
            {
                reportValidation.ValidationType = RiskAssessmentCategory.FromValue(assessmentTypeValue) ?? RiskAssessmentCategory.Technical;
            }
            reportValidation.ValidationComments = reader.GetValue<string>(FieldNames.fReportValidationComments);
            reportValidation.ValidatedBy = reader.GetValue<string>(FieldNames.fReportValidationValidatedBy);
            reportValidation.ValidatedDate = reader.IsDBNull(FieldNames.fReportValidationValidatedDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fReportValidationValidatedDate);
            // Set audit properties using reflection since they have private setters

            reportValidation.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
            reportValidation.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
            reportValidation.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
            reportValidation.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fUpdatedDate);


            return reportValidation;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Error mapping SqlDataReader to ReportValidation: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Maps SqlDataReader to ScoringPanel entity
    /// </summary>
    public static ScoringPanel MapToScoringPanel(SqlDataReader reader)
    {
        ScoringPanelID scoringPanelID = new(reader.GetValue<string>(FieldNames.fScoringPanelCode).ToString());
        ScoringPanel scoringPanel = new(scoringPanelID);

        scoringPanel.Code = reader.GetValue<string>(FieldNames.fScoringPanelCode);
        scoringPanel.HazardCode = reader.GetValue<string>(FieldNames.fScoringPanelHazardCode);
        scoringPanel.RiskAssessmentCode = reader.GetValue<string>(FieldNames.fScoringPanelRiskAssessmentCode);
        scoringPanel.SMSUserCode = reader.GetValue<string>(FieldNames.fScoringPanelSMSUserCode);
        scoringPanel.InitialLikelihood = reader.GetValue<int?>(FieldNames.fScoringPanelInitialLikelihood);
        scoringPanel.InitialSeverity = reader.GetValue<int?>(FieldNames.fScoringPanelInitialSeverity);
        scoringPanel.InitialScore = reader.GetValue<decimal?>(FieldNames.fScoringPanelInitialScore);
        scoringPanel.InitialRationale = reader.GetValue<string>(FieldNames.fScoringPanelInitialRationale);
        scoringPanel.ResidualLikelihood = reader.GetValue<int?>(FieldNames.fScoringPanelResidualLikelihood);
        scoringPanel.ResidualSeverity = reader.GetValue<int?>(FieldNames.fScoringPanelResidualSeverity);
        scoringPanel.ResidualScore = reader.GetValue<decimal?>(FieldNames.fScoringPanelResidualScore);
        scoringPanel.ResidualRationale = reader.GetValue<string>(FieldNames.fScoringPanelResidualRationale);
        
        scoringPanel.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        scoringPanel.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
        scoringPanel.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        scoringPanel.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fUpdatedDate);



        return scoringPanel;
    }

    /// <summary>
    /// Maps a SqlDataReader to an SMSStakeholderGroup entity
    /// </summary>
    /// <param name="reader">The SqlDataReader containing SMS stakeholder group data</param>
    /// <returns>A new SMSStakeholderGroup entity</returns>
    public static SMSStakeholderGroup MapToSMSStakeholderGroup(SqlDataReader reader)
    {
        try
        {
            var code = reader.GetValue<string>(FieldNames.fSMSStakeholderGroupCode) ?? string.Empty;
            SMSStakeholderGroupID id = new SMSStakeholderGroupID(code);
            SMSStakeholderGroup stakeholderGroup = new SMSStakeholderGroup(id);
            stakeholderGroup.Code = code;
            stakeholderGroup.Name = reader.GetValue<string>(FieldNames.fSMSStakeholderGroupName) ?? string.Empty;
            stakeholderGroup.Description = reader.GetValue<string>(FieldNames.fSMSStakeholderGroupDescription) ?? string.Empty;
            stakeholderGroup.ContactEmail = reader.HasColumn(FieldNames.fSMSStakeholderGroupContactEmail)
                ? reader.GetValue<string>(FieldNames.fSMSStakeholderGroupContactEmail)
                : string.Empty;
            stakeholderGroup.IsActive = reader.IsDBNull(FieldNames.fSMSStakeholderGroupIsActive) ? true : reader.GetBoolean(FieldNames.fSMSStakeholderGroupIsActive);
            
            stakeholderGroup.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
            stakeholderGroup.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
            stakeholderGroup.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
            stakeholderGroup.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fUpdatedDate);

            return stakeholderGroup;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Error mapping SqlDataReader to SMSStakeholderGroup: {ex.Message}", ex);
        }
    }

    public static SMSApplicationGroup MapToSMSApplicationGroup(SqlDataReader reader)
    {
        try
        {
            var code = reader.GetValue<string>(FieldNames.fSMSApplicationGroupCode) ?? string.Empty;
            SMSApplicationGroupID id = new SMSApplicationGroupID(code);
            SMSApplicationGroup applicationGroup = new SMSApplicationGroup(id);

            applicationGroup.Code = code;
            applicationGroup.Name = reader.GetValue<string>(FieldNames.fSMSApplicationGroupName) ?? string.Empty;
            applicationGroup.Description = reader.GetValue<string>(FieldNames.fSMSApplicationGroupDescription) ?? string.Empty;
            applicationGroup.ContactEmail = reader.HasColumn(FieldNames.fSMSApplicationGroupContactEmail)
                ? reader.GetValue<string>(FieldNames.fSMSApplicationGroupContactEmail)
                : string.Empty;
            applicationGroup.IsActive = reader.IsDBNull(FieldNames.fSMSApplicationGroupIsActive) ? true : reader.GetBoolean(FieldNames.fSMSApplicationGroupIsActive);
            
            applicationGroup.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
            applicationGroup.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
            applicationGroup.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
            applicationGroup.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fUpdatedDate);

            return applicationGroup;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Error mapping SqlDataReader to SMSApplicationGroup: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Maps SqlDataReader to SMSOrganizationalGroup entity
    /// </summary>
    public static SMSOrganizationalGroup MapToSMSOrganizationalGroup(SqlDataReader reader)
    {
        try
        {
            var code = reader.GetValue<string>(FieldNames.fSMSOrganizationalGroupCode) ?? string.Empty;
            SMSOrganizationalGroupID id = new SMSOrganizationalGroupID(code);
            SMSOrganizationalGroup organizationalGroup = new SMSOrganizationalGroup(id);

            organizationalGroup.Code = code;
            organizationalGroup.Name = reader.GetValue<string>(FieldNames.fSMSOrganizationalGroupName) ?? string.Empty;
            organizationalGroup.Description = reader.GetValue<string>(FieldNames.fSMSOrganizationalGroupDescription) ?? string.Empty;
            organizationalGroup.ContactEmail = reader.HasColumn(FieldNames.fSMSOrganizationalGroupContactEmail)
                ? reader.GetValue<string>(FieldNames.fSMSOrganizationalGroupContactEmail)
                : string.Empty;
            organizationalGroup.GroupType = reader.GetValue<string>(FieldNames.fSMSOrganizationalGroupGroupType) ?? "Organization";
            organizationalGroup.AuthorityLevel = reader.GetValue<string>(FieldNames.fSMSOrganizationalGroupAuthorityLevel) ?? "Standard";
            organizationalGroup.IsActive = reader.IsDBNull(FieldNames.fSMSOrganizationalGroupIsActive) ? true : reader.GetBoolean(FieldNames.fSMSOrganizationalGroupIsActive);
            
            organizationalGroup.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
            organizationalGroup.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
            organizationalGroup.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
            organizationalGroup.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? (DateTime?)null : reader.GetDateTime(FieldNames.fUpdatedDate);

            return organizationalGroup;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Error mapping SqlDataReader to SMSOrganizationalGroup: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Maps SqlDataReader to HazardFile entity
    /// </summary>
    public static HazardFile MapToHazardFile(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fHazardFileCode);
        HazardFileID hazardFileID = new(code);
        HazardFile hazardFile = new(hazardFileID);

        hazardFile.Code = code ?? string.Empty;
        hazardFile.HazardCode = reader.GetValue<string>(FieldNames.fHazardFileHazardCode) ?? string.Empty;
        hazardFile.ReportCode = reader.GetValue<string>(FieldNames.fHazardFileReportCode);
        hazardFile.FileName = reader.GetValue<string>(FieldNames.fHazardFileFileName) ?? string.Empty;
        hazardFile.FileType = reader.GetValue<string>(FieldNames.fHazardFileFileType) ?? string.Empty;
        hazardFile.ContentType = reader.GetValue<string>(FieldNames.fHazardFileContentType) ?? string.Empty;
        hazardFile.FileSizeBytes = reader.GetValue<long>(FieldNames.fHazardFileFileSizeBytes);
        hazardFile.FileSize = hazardFile.FileSizeBytes > 0
            ? hazardFile.FileSizeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : string.Empty;
        hazardFile.StorageType = reader.GetValue<string>(FieldNames.fHazardFileStorageType) ?? "FileSystem";
        hazardFile.FilePath = reader.GetValue<string>(FieldNames.fHazardFileFilePath);
        hazardFile.FileData = reader.GetValue<byte[]>(FieldNames.fHazardFileFileData);
        hazardFile.Description = reader.GetValue<string>(FieldNames.fHazardFileDescription);
        hazardFile.Category = reader.GetValue<string>(FieldNames.fHazardFileCategory);
        hazardFile.UploadedBy = reader.HasColumn(FieldNames.fHazardFileUploadedBy)
            ? reader.GetValue<string>(FieldNames.fHazardFileUploadedBy) ?? string.Empty
            : string.Empty;
        hazardFile.UploadedDate = reader.HasColumn(FieldNames.fHazardFileUploadedDate)
            ? (reader.IsDBNull(FieldNames.fHazardFileUploadedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fHazardFileUploadedDate))
            : null;
        hazardFile.IsConfidential = reader.IsDBNull(FieldNames.fHazardFileIsConfidential) ? false : reader.GetBoolean(FieldNames.fHazardFileIsConfidential);
        hazardFile.IsActive = reader.IsDBNull(FieldNames.fHazardFileIsActive) ? true : reader.GetBoolean(FieldNames.fHazardFileIsActive);
        hazardFile.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        hazardFile.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
        hazardFile.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        hazardFile.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);
        return hazardFile;
    }

    /// <summary>
    /// Maps SqlDataReader to SafetyPerformanceIndicator entity
    /// </summary>
    public static SafetyPerformanceIndicator MapToSafetyPerformanceIndicator(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fSPICode);
        SafetyPerformanceIndicatorID spiID = new(code);

        SafetyPerformanceIndicator spi = new(spiID,
            reader.GetValue<string>(FieldNames.fSPIName) ?? string.Empty,
            reader.GetValue<string>(FieldNames.fSPIDescription) ?? string.Empty,
            SMSSafetyPerformanceIndicatorType.GetAllValues().FirstOrDefault(t => t.Value == reader.GetValue<string>(FieldNames.fSPIIndicatorType)) ?? SMSSafetyPerformanceIndicatorType.IncidentRate,
            reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty);

        // Set the code property
        spi.Code = code ?? string.Empty;

        // Set additional properties
        spi.Status = SPIStatus.FromValue(reader.GetValue<string>(FieldNames.fSPIStatus)) ?? SPIStatus.Active;
        spi.MeasurementUnit = reader.GetValue<string>(FieldNames.fSPIMeasurementUnit) ?? string.Empty;
        spi.MeasurementFrequency = SPIMeasurementFrequency.GetAllValues().FirstOrDefault(f => f.Value == reader.GetValue<string>(FieldNames.fSPIMeasurementFrequency)) ?? SPIMeasurementFrequency.Monthly;
        spi.CalculationMethod = reader.GetValue<string>(FieldNames.fSPICalculationMethod) ?? string.Empty;
        spi.DataSource = reader.GetValue<string>(FieldNames.fSPIDataSource) ?? string.Empty;
        spi.TargetValue = reader.IsDBNull(FieldNames.fSPITargetValue) ? null : reader.GetValue<decimal?>(FieldNames.fSPITargetValue);
        spi.AcceptableRange = reader.IsDBNull(FieldNames.fSPIAcceptableRange) ? null : reader.GetValue<decimal?>(FieldNames.fSPIAcceptableRange);
        spi.WarningThreshold = reader.IsDBNull(FieldNames.fSPIWarningThreshold) ? null : reader.GetValue<decimal?>(FieldNames.fSPIWarningThreshold);
        spi.CriticalThreshold = reader.IsDBNull(FieldNames.fSPICriticalThreshold) ? null : reader.GetValue<decimal?>(FieldNames.fSPICriticalThreshold);
        spi.ResponsibleDepartment = reader.GetValue<string>(FieldNames.fSPIResponsibleDepartment) ?? string.Empty;
        spi.DataOwner = reader.GetValue<string>(FieldNames.fSPIDataOwner) ?? string.Empty;
        spi.ReviewAuthority = reader.GetValue<string>(FieldNames.fSPIReviewAuthority) ?? string.Empty;
        spi.NextReviewDate = reader.IsDBNull(FieldNames.fSPINextReviewDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSPINextReviewDate);
        spi.LastReviewDate = reader.IsDBNull(FieldNames.fSPILastReviewDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSPILastReviewDate);
        spi.LastReviewNotes = reader.GetValue<string>(FieldNames.fSPILastReviewNotes);
        spi.AlertsEnabled = reader.IsDBNull(FieldNames.fSPIAlertsEnabled) ? false : reader.GetValue<bool>(FieldNames.fSPIAlertsEnabled);
        spi.AlertRecipients = reader.GetValue<string>(FieldNames.fSPIAlertRecipients);

        // Set audit properties
        spi.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        spi.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
        spi.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        spi.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return spi;
    }

    /// <summary>
    /// Maps SqlDataReader to SPIDataPoint entity
    /// </summary>
    public static SPIDataPoint MapToSPIDataPoint(SqlDataReader reader)
    {
        var dataPoint = new SPIDataPoint(new SPIDataPointID(reader.GetValue<string>(FieldNames.fSPIDataPointCode)));

        dataPoint.Code = reader.GetValue<string>(FieldNames.fSPIDataPointCode);
        dataPoint.SPIId = reader.GetValue<string>(FieldNames.fSPIDataPointSPIId);
        dataPoint.Value = reader.GetValue<decimal>(FieldNames.fSPIDataPointValue);
        dataPoint.MeasurementDate = reader.GetValue<DateTime>(FieldNames.fSPIDataPointMeasurementDate);
        dataPoint.Period = reader.GetValue<string>(FieldNames.fSPIDataPointPeriod) ?? string.Empty;
        dataPoint.DataSource = reader.GetValue<string>(FieldNames.fSPIDataPointDataSource) ?? string.Empty;
        dataPoint.Notes = reader.GetValue<string>(FieldNames.fSPIDataPointNotes);
        dataPoint.IsVerified = reader.IsDBNull(FieldNames.fSPIDataPointIsVerified) ? false : reader.GetValue<bool>(FieldNames.fSPIDataPointIsVerified);
        dataPoint.VerifiedBy = reader.GetValue<string>(FieldNames.fSPIDataPointVerifiedBy);
        dataPoint.VerifiedDate = reader.IsDBNull(FieldNames.fSPIDataPointVerifiedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSPIDataPointVerifiedDate);
        
        dataPoint.CreatedBy = reader.GetValue<string>(FieldNames.fSPIDataPointCreatedBy) ?? string.Empty;
        dataPoint.CreatedDate = reader.IsDBNull(FieldNames.fSPIDataPointCreatedDate) ? DateTime.Now : reader.GetValue<DateTime>(FieldNames.fSPIDataPointCreatedDate);
        dataPoint.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy) ?? string.Empty;
        dataPoint.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? DateTime.Now : reader.GetValue<DateTime>(FieldNames.fUpdatedDate);
        

        return dataPoint;
    }
    #endregion

    #region SMS Audit Management Entity Mappers

    /// <summary>
    /// Maps SqlDataReader to SMSAuditPlan entity
    /// </summary>
    public static SMSAuditPlan MapToSMSAuditPlan(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fSMSAuditPlanCode);
        var createdBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        SMSAuditPlanID auditPlanId = new(code);
        SMSAuditPlan auditPlan = new(auditPlanId, createdBy);

        auditPlan.Code = code ?? string.Empty;
        auditPlan.Name = reader.GetValue<string>(FieldNames.fSMSAuditPlanName) ?? string.Empty;
        auditPlan.Description = reader.GetValue<string>(FieldNames.fSMSAuditPlanDescription) ?? string.Empty;
        auditPlan.AuditType = reader.GetValue<string>(FieldNames.fSMSAuditPlanAuditType) ?? string.Empty;
        auditPlan.Scope = reader.GetValue<string>(FieldNames.fSMSAuditPlanScope) ?? string.Empty;
        auditPlan.Objectives = reader.GetValue<string>(FieldNames.fSMSAuditPlanObjectives) ?? string.Empty;
        auditPlan.PlannedStartDate = reader.IsDBNull(FieldNames.fSMSAuditPlanPlannedStartDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fSMSAuditPlanPlannedStartDate);
        auditPlan.PlannedEndDate = reader.IsDBNull(FieldNames.fSMSAuditPlanPlannedEndDate) ? DateTime.Now.AddHours(1) : reader.GetDateTime(FieldNames.fSMSAuditPlanPlannedEndDate);
        auditPlan.LeadAuditor = reader.GetValue<string>(FieldNames.fSMSAuditPlanLeadAuditor) ?? string.Empty;
        auditPlan.AuditorTeam = reader.GetValue<string>(FieldNames.fSMSAuditPlanAuditorTeam) ?? string.Empty;
        auditPlan.ResponsibleDepartment = reader.GetValue<string>(FieldNames.fSMSAuditPlanResponsibleDepartment) ?? string.Empty;
        auditPlan.Status = reader.GetValue<string>(FieldNames.fSMSAuditPlanStatus) ?? string.Empty;
        auditPlan.Priority = reader.GetValue<string>(FieldNames.fSMSAuditPlanPriority) ?? string.Empty;
        auditPlan.RecurrencePattern = reader.GetValue<string>(FieldNames.fSMSAuditPlanRecurrencePattern);
        auditPlan.RequiresApproval = reader.IsDBNull(FieldNames.fSMSAuditPlanRequiresApproval) ? false : reader.GetValue<bool>(FieldNames.fSMSAuditPlanRequiresApproval);
        auditPlan.ApprovedBy = reader.GetValue<string>(FieldNames.fSMSAuditPlanApprovedBy);
        auditPlan.ApprovedDate = reader.IsDBNull(FieldNames.fSMSAuditPlanApprovedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSMSAuditPlanApprovedDate);
        auditPlan.ExpectedDurationHours = reader.IsDBNull(FieldNames.fSMSAuditPlanExpectedDurationHours) ? 0 : reader.GetInt32(FieldNames.fSMSAuditPlanExpectedDurationHours);
        auditPlan.Notes = reader.GetValue<string>(FieldNames.fSMSAuditPlanNotes) ?? string.Empty; // ADDED MISSING FIELD

        // Audit properties
        auditPlan.CreatedBy = createdBy;
        auditPlan.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
        auditPlan.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        auditPlan.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return auditPlan;
    }

    /// <summary>
    /// Maps SqlDataReader to SMSAudit entity
    /// </summary>
    public static SMSAudit MapToSMSAudit(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fSMSAuditCode);
        var createdBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        SMSAuditID auditId = new(code);
        SMSAudit audit = new(auditId, createdBy);

        audit.Code = code ?? string.Empty;
        audit.Name = reader.GetValue<string>(FieldNames.fSMSAuditName) ?? string.Empty;
        audit.Description = reader.GetValue<string>(FieldNames.fSMSAuditDescription) ?? string.Empty;
        audit.AuditPlanCode = reader.GetValue<string>(FieldNames.fSMSAuditAuditPlanCode);
        audit.AuditType = reader.GetValue<string>(FieldNames.fSMSAuditAuditType) ?? string.Empty;
        audit.Scope = reader.GetValue<string>(FieldNames.fSMSAuditScope) ?? string.Empty;
        audit.Objectives = reader.GetValue<string>(FieldNames.fSMSAuditObjectives) ?? string.Empty;
        audit.ScheduledStartDate = reader.IsDBNull(FieldNames.fSMSAuditScheduledStartDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fSMSAuditScheduledStartDate);
        audit.ScheduledEndDate = reader.IsDBNull(FieldNames.fSMSAuditScheduledEndDate) ? DateTime.Now.AddHours(1) : reader.GetDateTime(FieldNames.fSMSAuditScheduledEndDate);
        audit.ActualStartDate = reader.IsDBNull(FieldNames.fSMSAuditActualStartDate) ? null : reader.GetDateTime(FieldNames.fSMSAuditActualStartDate);
        audit.ActualEndDate = reader.IsDBNull(FieldNames.fSMSAuditActualEndDate) ? null : reader.GetDateTime(FieldNames.fSMSAuditActualEndDate);
        audit.LeadAuditor = reader.GetValue<string>(FieldNames.fSMSAuditLeadAuditor) ?? string.Empty;
        audit.AuditorTeam = reader.GetValue<string>(FieldNames.fSMSAuditAuditorTeam) ?? string.Empty;
        audit.ResponsibleDepartment = reader.GetValue<string>(FieldNames.fSMSAuditResponsibleDepartment) ?? string.Empty;
        audit.Status = reader.GetValue<string>(FieldNames.fSMSAuditStatus) ?? string.Empty;
        audit.Priority = reader.GetValue<string>(FieldNames.fSMSAuditPriority) ?? string.Empty;
        audit.ContactPerson = reader.GetValue<string>(FieldNames.fSMSAuditContactPerson);
        audit.AuditLocation = reader.GetValue<string>(FieldNames.fSMSAuditLocation);
        audit.TotalFindings = reader.IsDBNull(FieldNames.fSMSAuditTotalFindings) ? 0 : reader.GetValue<int>(FieldNames.fSMSAuditTotalFindings);
        audit.CriticalFindings = reader.IsDBNull(FieldNames.fSMSAuditCriticalFindings) ? 0 : reader.GetValue<int>(FieldNames.fSMSAuditCriticalFindings);
        audit.MajorFindings = reader.IsDBNull(FieldNames.fSMSAuditMajorFindings) ? 0 : reader.GetValue<int>(FieldNames.fSMSAuditMajorFindings);
        audit.MinorFindings = reader.IsDBNull(FieldNames.fSMSAuditMinorFindings) ? 0 : reader.GetValue<int>(FieldNames.fSMSAuditMinorFindings);
        audit.Observations = reader.IsDBNull(FieldNames.fSMSAuditObservations) ? 0 : reader.GetValue<int>(FieldNames.fSMSAuditObservations);
        audit.ReportSubmittedDate = reader.IsDBNull(FieldNames.fSMSAuditReportSubmittedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSMSAuditReportSubmittedDate);
        audit.ExecutiveSummary = reader.GetValue<string>(FieldNames.fSMSAuditExecutiveSummary);
        audit.Notes = reader.GetValue<string>(FieldNames.fSMSAuditNotes);

        // Audit properties
        audit.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        audit.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
        audit.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        audit.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return audit;
    }

    /// <summary>
    /// Maps SqlDataReader to SMSAuditFinding entity
    /// </summary>
    public static SMSAuditFinding MapToSMSAuditFinding(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fSMSAuditFindingCode);
        var createdBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        SMSAuditFindingID findingId = new(code);
        SMSAuditFinding finding = new(findingId, createdBy);

        finding.Code = code ?? string.Empty;
        finding.AuditCode = reader.GetValue<string>(FieldNames.fSMSAuditFindingAuditCode) ?? string.Empty;
        finding.Title = reader.GetValue<string>(FieldNames.fSMSAuditFindingTitle) ?? string.Empty;
        finding.Description = reader.GetValue<string>(FieldNames.fSMSAuditFindingDescription) ?? string.Empty;
        finding.Severity = reader.GetValue<string>(FieldNames.fSMSAuditFindingSeverity) ?? string.Empty;
        finding.Category = reader.GetValue<string>(FieldNames.fSMSAuditFindingCategory) ?? string.Empty;
        finding.Status = reader.GetValue<string>(FieldNames.fSMSAuditFindingStatus) ?? string.Empty;
        finding.DiscoveredDate = reader.IsDBNull(FieldNames.fSMSAuditFindingDiscoveredDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fSMSAuditFindingDiscoveredDate);
        finding.ResponsiblePerson = reader.GetValue<string>(FieldNames.fSMSAuditFindingResponsiblePerson) ?? string.Empty;
        finding.TargetResolutionDate = reader.IsDBNull(FieldNames.fSMSAuditFindingTargetResolutionDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSMSAuditFindingTargetResolutionDate);
        finding.ActualResolutionDate = reader.IsDBNull(FieldNames.fSMSAuditFindingActualResolutionDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSMSAuditFindingActualResolutionDate);
        finding.CorrectiveAction = reader.GetValue<string>(FieldNames.fSMSAuditFindingCorrectiveAction);
        finding.RootCauseAnalysis = reader.GetValue<string>(FieldNames.fSMSAuditFindingRootCauseAnalysis);
        finding.VerificationRequired = reader.IsDBNull(FieldNames.fSMSAuditFindingVerificationRequired) ? false : reader.GetValue<bool>(FieldNames.fSMSAuditFindingVerificationRequired);
        finding.VerifiedBy = reader.GetValue<string>(FieldNames.fSMSAuditFindingVerifiedBy);
        finding.VerificationDate = reader.IsDBNull(FieldNames.fSMSAuditFindingVerificationDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSMSAuditFindingVerificationDate);
        finding.Notes = reader.GetValue<string>(FieldNames.fSMSAuditFindingNotes);

        // Audit properties
        finding.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        finding.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
        finding.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        finding.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return finding;
    }

    /// <summary>
    /// Maps SqlDataReader to SMSAuditEvidence entity
    /// </summary>
    public static SMSAuditEvidence MapToSMSAuditEvidence(SqlDataReader reader)
    {
        var code = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceCode);
        var createdBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        SMSAuditEvidenceID evidenceId = new(code);
        SMSAuditEvidence evidence = new(evidenceId, createdBy);

        evidence.Code = code ?? string.Empty;
        evidence.AuditCode = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceAuditCode) ?? string.Empty;
        evidence.FindingCode = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceFindingCode);
        evidence.Title = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceTitle) ?? string.Empty;
        evidence.Description = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceDescription) ?? string.Empty;
        evidence.EvidenceType = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceType) ?? string.Empty;
        evidence.Source = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceSource) ?? string.Empty;
        evidence.CollectedBy = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceCollectedBy) ?? string.Empty;
        evidence.CollectionDate = reader.IsDBNull(FieldNames.fSMSAuditEvidenceCollectionDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fSMSAuditEvidenceCollectionDate);
        evidence.FilePath = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceFilePath);
        evidence.FileSize = reader.IsDBNull(FieldNames.fSMSAuditEvidenceFileSize) ? 0 : reader.GetInt64(FieldNames.fSMSAuditEvidenceFileSize);
        evidence.ContentType = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceContentType);
        evidence.StorageLocation = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceStorageLocation) ?? "FileSystem";
        evidence.ConfidentialityLevel = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceConfidentialityLevel) ?? "Standard";
        evidence.RetentionPeriodMonths = reader.IsDBNull(FieldNames.fSMSAuditEvidenceRetentionPeriodMonths) ? 24 : reader.GetValue<int>(FieldNames.fSMSAuditEvidenceRetentionPeriodMonths);
        evidence.RetentionReason = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceRetentionReason) ?? "SMS Compliance";
        evidence.IsVerified = reader.IsDBNull(FieldNames.fSMSAuditEvidenceIsVerified) ? false : reader.GetValue<bool>(FieldNames.fSMSAuditEvidenceIsVerified);
        evidence.VerifiedBy = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceVerifiedBy);
        evidence.VerificationDate = reader.IsDBNull(FieldNames.fSMSAuditEvidenceVerificationDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSMSAuditEvidenceVerificationDate);
        evidence.IsArchived = reader.IsDBNull(FieldNames.fSMSAuditEvidenceIsArchived) ? false : reader.GetValue<bool>(FieldNames.fSMSAuditEvidenceIsArchived);
        evidence.ArchivedDate = reader.IsDBNull(FieldNames.fSMSAuditEvidenceArchivedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fSMSAuditEvidenceArchivedDate);
        evidence.Notes = reader.GetValue<string>(FieldNames.fSMSAuditEvidenceNotes);

        // Audit properties
        evidence.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        evidence.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
        evidence.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        evidence.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return evidence;
    }

    /// <summary>
    /// Maps SqlDataReader to HazardReportTracking entity
    /// </summary>
    public static HazardReportTracking MapToHazardReportTracking(SqlDataReader reader)
    {
        var trackingCode = reader.GetValue<string>(FieldNames.fHazardReportTrackingTrackingCode);
        HazardReportTrackingID hazardReportTrackingID = new(trackingCode);
        HazardReportTracking hazardReportTracking = new(hazardReportTrackingID);

        hazardReportTracking.HazardCode = reader.GetValue<string>(FieldNames.fHazardReportTrackingHazardCode) ?? string.Empty;
        hazardReportTracking.ReportCode = reader.GetValue<string>(FieldNames.fHazardReportTrackingReportCode);
        hazardReportTracking.TrackingCode = trackingCode ?? string.Empty;

        // Audit properties
        hazardReportTracking.CreatedBy = reader.GetValue<string>(FieldNames.fCreatedBy) ?? string.Empty;
        hazardReportTracking.CreatedDate = reader.IsDBNull(FieldNames.fCreatedDate) ? DateTime.Now : reader.GetDateTime(FieldNames.fCreatedDate);
        hazardReportTracking.UpdatedBy = reader.GetValue<string>(FieldNames.fUpdatedBy);
        hazardReportTracking.UpdatedDate = reader.IsDBNull(FieldNames.fUpdatedDate) ? null : reader.GetValue<DateTime?>(FieldNames.fUpdatedDate);

        return hazardReportTracking;
    }

    #endregion
}



