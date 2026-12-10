//-----------------------------------------------------------------------
// <copyright file="QueryAccessAuditService.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: Service for auditing data access through queries
//                  Tracks who accessed what data and when for compliance and security
// </copyright>
//-----------------------------------------------------------------------



using Microsoft.Extensions.Logging;
using SMS_Application.Common;
using SMS_Application.Interfaces;
using SMS_Domain.Enums;

namespace SMS_Application.Services;

/// <summary>
/// Implementation of query access audit service
/// </summary>
public class QueryAccessAuditService : IQueryAccessAuditService
{
    private readonly SMSSystemService _systemService;
    private readonly ILogger<QueryAccessAuditService> _logger;

    public QueryAccessAuditService(
        SMSSystemService systemService,
        ILogger<QueryAccessAuditService> logger)
    {
        _systemService = systemService ?? throw new ArgumentNullException(nameof(systemService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task LogQueryAccessAsync(string userId, string queryType, string resourceIdentifier, string accessType, CancellationToken cancellationToken = default)
    {
        await LogQueryAccessAsync(userId, queryType, resourceIdentifier, accessType, null, cancellationToken);
    }

    public async Task LogQueryAccessAsync(string userId, string queryType, string resourceIdentifier, string accessType, string additionalContext, CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogApplicationInformation("Query Access: User '{UserId}' accessed {ResourceIdentifier} via {QueryType} ({AccessType})",
                ApplicationEventIds.Information,
                userId, resourceIdentifier, queryType, accessType);

            // Extract entity name from query type for better module organization
            // Example: "GetHazardLocationsByHazardCodeQuery" -> "HazardLocation"
            var moduleName = AuditLogNaming.ResolveModuleName(queryType, resourceIdentifier);
            
            // Use the shortened query name (without "Query" suffix) as the function name for better specificity
            var functionName = AuditLogNaming.ResolveFunctionName(queryType);

            // Create audit log entry for data access
            var auditEntry = new AuditLogEntry(new AuditLogEntryID(Guid.NewGuid().ToString()))
            {
                UserID = userId,
                EventDateTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                MessageType = AuditMessageType.Query,
                Severity = "INFORMATION",
                Module = moduleName, // Now shows entity name like "HazardLocation" instead of generic "SMS_QueryAudit"
                Function = functionName, // Now shows "GetHazardLocationsByHazardCode" instead of generic "GetByHazard"
                Description = $"User '{userId}' performed {accessType} on {resourceIdentifier} using {queryType}" +
                             (string.IsNullOrEmpty(additionalContext) ? "" : $". Context: {additionalContext}")
            };

            var result = await _systemService.AddAuditLogEntryAsync(auditEntry, cancellationToken);

            if (!result.IsSuccess)
            {
                _logger.LogApplicationWarning("Failed to log query access audit for user {UserId}",
                    ApplicationEventIds.Warning,
                    userId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError("Error logging query access audit for user {UserId}",
                ApplicationEventIds.Error,
                ex,
                userId);
            // Don't throw - audit logging failure shouldn't break query operations
        }
    }

}

