using Microsoft.Extensions.Logging;
using SMS_Application.Queries;
using SMS_Domain.Entities;

namespace SMS_Application.QueryHandlers;

public sealed class GetAllAuditLogEntriesQueryHandler : BaseQueryBundle, IBaseRequestHandler<GetAllAuditLogEntriesQuery, Result<List<AuditLogEntry>>>
{
    private readonly SystemDataService _dataService;
    private readonly ILogger<GetAllAuditLogEntriesQueryHandler> _logger;

    public GetAllAuditLogEntriesQueryHandler(SystemDataService dataService, ILogger<GetAllAuditLogEntriesQueryHandler> logger)
    {
        _dataService = dataService ?? throw new ArgumentNullException(nameof(dataService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<Result<List<AuditLogEntry>>> HandleAsync(GetAllAuditLogEntriesQuery request, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Processing GetAllAuditLogEntriesQuery", ApplicationEventIds.Information);
            return await _dataService.GetAllAuditLogEntriesAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error processing GetAllAuditLogEntriesQuery", ApplicationEventIds.Error);
            return Result<List<AuditLogEntry>>.Failure<List<AuditLogEntry>>(DomainErrors.GeneralError.UnProcessableRequest);
        }
    }
}