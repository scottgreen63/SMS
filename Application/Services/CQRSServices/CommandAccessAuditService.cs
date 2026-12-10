//-----------------------------------------------------------------------
// <copyright file="CommandAccessAuditService.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: Service for auditing command execution and business actions
//                  Tracks who performed what actions and when for compliance and security
//                  CONSISTENT with QueryAccessAuditService for unified CQRS audit trail
// </copyright>
//-----------------------------------------------------------------------



using Microsoft.Extensions.Logging;
using SMS_Application.Common;
using SMS_Application.Interfaces;
using SMS_Domain.Enums;

namespace SMS_Application.Services;

/// <summary>
/// Implementation of command execution audit service
/// CONSISTENT PATTERN with QueryAccessAuditService for unified maintenance
/// </summary>
public class CommandAccessAuditService : ICommandAccessAuditService
{
    private readonly SMSSystemService _systemService;
    private readonly ILogger<CommandAccessAuditService> _logger;

    public CommandAccessAuditService(
        SMSSystemService systemService,
        ILogger<CommandAccessAuditService> logger)
    {
        _systemService = systemService ?? throw new ArgumentNullException(nameof(systemService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task LogCommandExecutionAsync(string userId, string commandType, string resourceIdentifier, string actionType, CancellationToken cancellationToken = default)
    {
        await LogCommandExecutionAsync(userId, commandType, resourceIdentifier, actionType, null, cancellationToken);
    }

    public async Task LogCommandExecutionAsync(string userId, string commandType, string resourceIdentifier, string actionType, string additionalContext, CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogApplicationInformation("Command Execution: User '{UserId}' executed {ResourceIdentifier} via {CommandType} ({ActionType})",
                ApplicationEventIds.Information,
                userId, resourceIdentifier, commandType, actionType);

            // Extract entity name from command type for better module organization (SAME PATTERN as QueryAccessAuditService)
            // Example: "CreateHazardLocationCommand" -> "HazardLocation"
            var moduleName = AuditLogNaming.ResolveModuleName(commandType, resourceIdentifier);
            
            // Use the shortened command name (without "Command" suffix) as the function name for better specificity
            var functionName = AuditLogNaming.ResolveFunctionName(commandType);

            // Create audit log entry for command execution
            var auditEntry = new AuditLogEntry(new AuditLogEntryID(Guid.NewGuid().ToString()))
            {
                UserID = userId,
                EventDateTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                MessageType = AuditMessageType.Command,
                Severity = "INFORMATION",
                Module = moduleName, // Shows entity name like "HazardLocation" instead of generic "SMS_CommandAudit"
                Function = functionName, // Shows "CreateHazardLocation" instead of generic "Create"
                Description = $"User '{userId}' performed {actionType} on {resourceIdentifier} using {commandType}" +
                             (string.IsNullOrEmpty(additionalContext) ? "" : $". Context: {additionalContext}")
            };

            var result = await _systemService.AddAuditLogEntryAsync(auditEntry, cancellationToken);

            if (!result.IsSuccess)
            {
                _logger.LogApplicationWarning("Failed to log command execution audit for user {UserId}",
                    ApplicationEventIds.Warning,
                    userId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError("Error logging command execution audit for user {UserId}",
                ApplicationEventIds.Error,
                ex,
                userId);
            // Don't throw - audit logging failure shouldn't break command operations
        }
    }

}

