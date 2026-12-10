//-----------------------------------------------------------------------
// <copyright file="SMSSystemRepository.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: Repository implementing data access operations for SMS system entities with stored procedure integration.
//                  Repository implementation providing data access operations
//                  with stored procedure integration and entity mapping.
// </copyright>
//-----------------------------------------------------------------------

using SMS_Domain.Entities;

using Microsoft.FeatureManagement;

using SMS_Domain.Errors;

using SMS_Infrastructure.Interfaces;

namespace SMS_Infrastructure.Persistence;

public sealed class SMSSystemRepository : BaseRepository<SMSSystemRepository, AuditLogEntry>
{
    private readonly ILogger<SMSSystemRepository> _logger;
    private readonly string _logheader;
    private readonly string _connectionString;
    private readonly IConfiguration _configuration;
    private readonly IFeatureManager _featureManager;

    public SMSSystemRepository(ILogger<SMSSystemRepository> logger, ILogSupport logsupport, IConfiguration configuration, IFeatureManager featureManager) : base(logger, logsupport, configuration)
    {
        _configuration = configuration;
        _featureManager = featureManager;
        _logger = base.Logger;
        _logheader = base.LogHeader;
        _connectionString = ConnectionString;
        _logger.LogInfrastructureInformation(InfrastructureEventIds.InfrastructureEvent, $"{_logheader}");
    }

    public async Task<Result<List<AuditLogEntry>>> GetAllAuditLogEntriesAsync(CancellationToken ct = default)
    {
        try
        {
            _logger.LogInfrastructureGetItems($"{_logheader} {StoredProcs.pr_AuditLog_GetAll}", null);

            using SqlConnection sql = new(_connectionString);
            using SqlCommand cmd = new(StoredProcs.pr_AuditLog_GetAll, sql)
            {
                CommandType = CommandType.StoredProcedure
            };

            var entries = new List<AuditLogEntry>();
            await sql.OpenAsync(ct).ConfigureAwait(false);
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                entries.Add(Mappers.MapToAuditLogEntry(reader));
            }

            return Result<List<AuditLogEntry>>.Success(entries);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogInfrastructureGetItemsError($"{_logheader} {ex.Message}", null);
            return Result<List<AuditLogEntry>>.Failure<List<AuditLogEntry>>(DomainErrors.GeneralError.UnProcessableRequest);
        }
    }

    public async Task<Result<bool>> PurgeAuditLogEntriesAsync(CancellationToken ct = default)
    {
        try
        {
            _logger.LogInfrastructureDeleteItem($"{_logheader} {StoredProcs.pr_AuditLog_DeleteAll}", null);

            using SqlConnection sql = new(_connectionString);
            using SqlCommand cmd = new(StoredProcs.pr_AuditLog_DeleteAll, sql)
            {
                CommandType = CommandType.StoredProcedure
            };

            await sql.OpenAsync(ct).ConfigureAwait(false);
            var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return Result<bool>.Success(Convert.ToInt32(result) >= 0);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogInfrastructureDeleteItemError($"{_logheader} {ex.Message}", null);
            return Result<bool>.Failure<bool>(DomainErrors.GeneralError.UnProcessableRequest);
        }
    }

    public async Task<Result<bool>> AddAuditLogEntryAsync(AuditLogEntry auditLogEntry, CancellationToken ct = default)
    {

        try
        {
            _logger.LogInfrastructurePostItem($"{_logheader} {StoredProcs.cn_spAddAuditLogEntry}", null);

            using SqlConnection sql = new(_connectionString);
            using SqlCommand cmd = new(StoredProcs.cn_spAddAuditLogEntry, sql)
            {
                CommandType = System.Data.CommandType.StoredProcedure,
                CommandTimeout = 5
            };


            cmd.Parameters.Add(DataAccess.Parameter(ParameterNames.pmUserID, auditLogEntry.UserID));
            cmd.Parameters.Add(DataAccess.Parameter(ParameterNames.pmMessageType, auditLogEntry.MessageType));
            cmd.Parameters.Add(DataAccess.Parameter(ParameterNames.pmSeverity, auditLogEntry.Severity));
            cmd.Parameters.Add(DataAccess.Parameter(ParameterNames.pmModule, auditLogEntry.Module));
            cmd.Parameters.Add(DataAccess.Parameter(ParameterNames.pmFunction, auditLogEntry.Function));
            cmd.Parameters.Add(DataAccess.Parameter(ParameterNames.pmDescription, auditLogEntry.Description));
            //cmd.Parameters.Add(DataAccess.Parameter("@ReturnVal", course.Id));


            await sql.OpenAsync(ct).ConfigureAwait(false);
            
            int rowsAffected = (int)await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await sql.CloseAsync().ConfigureAwait(false);

            bool success = rowsAffected > 0;

            if (success)
                return Result<bool>.Success(true);
            else
                return Result<bool>.Failure<bool>(DomainErrors.SystemError.AuditLogEntryError);// No rows were affected
        }
        catch (Exception ex)
        {
            _logger.LogInfrastructurePostItemError($"{_logheader} {ex.Message}", null);
            return Result<bool>.Failure<bool>(DomainErrors.SystemError.AuditLogEntryError);
        }
    }

    public Task<Result<int>> GetAdminPasscodeAsync()
    {
        _logger.LogInfrastructureGetItem($"{_logheader} Get Admin Passcode", null);
        return Task.FromResult<Result<int>>(Convert.ToInt32(_configuration["AdminPasscode"]));
    }

    public async Task<Result<bool>> GetFeatureEnabledAsync(string featurename)
    {
        var result = await _featureManager.IsEnabledAsync(featurename);

        return Task.FromResult<Result<bool>>(result).Result;
    }


}


