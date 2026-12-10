using Microsoft.Extensions.Logging;
using SMS_Application.Commands;

namespace SMS_Application.CommandHandlers;

public sealed class PurgeAuditLogEntriesCommandHandler : BaseCommandBundle, IBaseRequestHandler<PurgeAuditLogEntriesCommand, Result<bool>>
{
    private readonly SystemDataService _dataService;
    private readonly ILogger<PurgeAuditLogEntriesCommandHandler> _logger;

    public PurgeAuditLogEntriesCommandHandler(SystemDataService dataService, ILogger<PurgeAuditLogEntriesCommandHandler> logger)
    {
        _dataService = dataService ?? throw new ArgumentNullException(nameof(dataService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<Result<bool>> HandleAsync(PurgeAuditLogEntriesCommand request, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Processing PurgeAuditLogEntriesCommand", ApplicationEventIds.Information);
            return await _dataService.PurgeAuditLogEntriesAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error processing PurgeAuditLogEntriesCommand", ApplicationEventIds.Error);
            return Result<bool>.Failure<bool>(DomainErrors.GeneralError.UnProcessableRequest);
        }
    }
}