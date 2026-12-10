using SMS_Application.Commands;
using SMS_Application.Interfaces;
using SMS_Application.Queries;
using SMS_Domain.Entities;
using SMS_Domain.Enums;
using SMS_Domain.Errors;
using SMS3.Configuration;

namespace SMS3.Components.Shared;

public interface IReportValidationResetService
{
    Task<Result<bool>> ResetAsync(string reportCode, string updatedBy, CancellationToken cancellationToken = default);
}

public sealed class ReportValidationResetService : IReportValidationResetService
{
    private readonly IBaseMediator _mediator;
    private readonly ILogger<ReportValidationResetService> _logger;

    public ReportValidationResetService(
        IBaseMediator mediator,
        ILogger<ReportValidationResetService> logger)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<Result<bool>> ResetAsync(
        string reportCode,
        string updatedBy,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
        {
            return Result<bool>.Failure<bool>(DomainErrors.ReportError.NullOrEmpty);
        }

        var normalizedReportCode = reportCode.Trim();
        var reportId = new ReportID(normalizedReportCode);

        try
        {
            _logger.LogInformation("Resetting report validation for report {ReportCode}", normalizedReportCode);

            var hazardResult = await _mediator.SendAsync(
                new GetHazardsByReportCodeQuery(reportId),
                cancellationToken);

            if (hazardResult.IsFailure)
            {
                _logger.LogError(
                    "Unable to load hazards for report {ReportCode} during reset: {Error}",
                    normalizedReportCode,
                    hazardResult.Error?.Message ?? "Unknown error");
                return Result<bool>.Failure<bool>(hazardResult.Error ?? DomainErrors.HazardError.UpdateFailed);
            }

            foreach (var hazard in hazardResult.Value ?? [])
            {
                hazard.HazardRiskLevel = RiskLevel.Unkonwn;
                hazard.InitialAverageScore = 0;
                hazard.ResidualAverageScore = 0;
                hazard.ResidualRiskMatrixCode = "TBD";
                hazard.InitialRiskMatrixCode = "TBD";

                var hazardResetResult = await _mediator.SendAsync(
                    new ResetHazardScoresCommand(hazard),
                    cancellationToken);

                if (hazardResetResult.IsFailure)
                {
                    _logger.LogError(
                        "Unable to reset hazard {HazardCode} for report {ReportCode}: {Error}",
                        hazard.Code,
                        normalizedReportCode,
                        hazardResetResult.Error?.Message ?? "Unknown error");
                    return Result<bool>.Failure<bool>(hazardResetResult.Error ?? DomainErrors.HazardError.UpdateFailed);
                }
            }

            var validationResult = await _mediator.SendAsync(
                new GetReportValidationByReportIdQuery(reportId),
                cancellationToken);

            if (validationResult.IsSuccess && validationResult.Value is not null)
            {
                var resetResult = await _mediator.SendAsync(
                    new ResetReportValidationCommand(new ReportValidationID(validationResult.Value.Code)),
                    cancellationToken);

                if (resetResult.IsFailure)
                {
                    _logger.LogError(
                        "Unable to reset report validation {ValidationCode} for report {ReportCode}: {Error}",
                        validationResult.Value.Code,
                        normalizedReportCode,
                        resetResult.Error?.Message ?? "Unknown error");
                    return Result<bool>.Failure<bool>(resetResult.Error ?? DomainErrors.ReportValidationError.UpdateFailed);
                }

                var closeInvestigationsResult = await CloseActiveInvestigationsAsync(
                    normalizedReportCode,
                    hazardResult.Value ?? [],
                    updatedBy,
                    cancellationToken);
                if (closeInvestigationsResult.IsFailure)
                {
                    return closeInvestigationsResult;
                }

                return await UpdateReportStatusAsync(
                    normalizedReportCode,
                    ReportStatus.ReadyForProcessing,
                    updatedBy,
                    cancellationToken);
            }

            if (validationResult.Error?.Code != DomainErrors.ReportValidationError.NotFound.Code)
            {
                _logger.LogError(
                    "Unable to locate report validation for report {ReportCode}: {Error}",
                    normalizedReportCode,
                    validationResult.Error?.Message ?? "Unknown error");
                return Result<bool>.Failure<bool>(validationResult.Error ?? DomainErrors.ReportValidationError.NotFound);
            }

            var validation = ReportValidation.Create(
                normalizedReportCode,
                string.IsNullOrWhiteSpace(updatedBy) ? SystemConstants.FlyPdxApiSource : updatedBy.Trim());
            validation.ValidationComments = $"Created from report reset workflow on {DateTime.Now:yyyy-MM-dd HH:mm}";

            var createResult = await _mediator.SendAsync(
                new CreateReportValidationCommand(validation),
                cancellationToken);

            if (createResult.IsFailure)
            {
                _logger.LogError(
                    "Unable to create report validation for report {ReportCode}: {Error}",
                    normalizedReportCode,
                    createResult.Error?.Message ?? "Unknown error");
                return Result<bool>.Failure<bool>(createResult.Error ?? DomainErrors.ReportValidationError.CreateFailed);
            }

            var closeNewValidationInvestigationsResult = await CloseActiveInvestigationsAsync(
                normalizedReportCode,
                hazardResult.Value ?? [],
                updatedBy,
                cancellationToken);
            if (closeNewValidationInvestigationsResult.IsFailure)
            {
                return closeNewValidationInvestigationsResult;
            }

            return await UpdateReportStatusAsync(
                normalizedReportCode,
                ReportStatus.NeedsValidation,
                updatedBy,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error resetting report validation for report {ReportCode}", normalizedReportCode);
            return Result<bool>.Failure<bool>(DomainErrors.ReportValidationError.UpdateFailed);
        }
    }

    private async Task<Result<bool>> CloseActiveInvestigationsAsync(
        string reportCode,
        IReadOnlyCollection<Hazard> hazards,
        string updatedBy,
        CancellationToken cancellationToken)
    {
        var investigationsResult = await _mediator.SendAsync(
            new GetAllInvestigationsQuery(),
            cancellationToken);

        if (investigationsResult.IsFailure)
        {
            _logger.LogError(
                "Unable to load investigations while resetting report {ReportCode}: {Error}",
                reportCode,
                investigationsResult.Error?.Message ?? "Unknown error");
            return Result<bool>.Failure<bool>(investigationsResult.Error ?? DomainErrors.InvestigationError.NotFound);
        }

        var hazardCodes = hazards
            .Select(hazard => hazard.Code?.Trim())
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var activeInvestigations = (investigationsResult.Value ?? [])
            .Where(investigation =>
                string.Equals(investigation.ReportCode?.Trim(), reportCode, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(investigation.HazardCode)
                    && hazardCodes.Contains(investigation.HazardCode.Trim())))
            .Where(investigation => InvestigationStatus.FromValue(investigation.Status)?.IsActiveStatus == true)
            .ToList();

        foreach (var investigation in activeInvestigations)
        {
            investigation.Status = InvestigationStatus.InvestigationComplete;
            investigation.DecisionType = "RETURN_TO_VALIDATION";
            investigation.CompletedDate ??= DateTime.Now;
            investigation.UpdatedBy = string.IsNullOrWhiteSpace(updatedBy)
                ? SystemConstants.FlyPdxApiSource
                : updatedBy.Trim();
            investigation.UpdatedDate = DateTime.Now;

            var updateResult = await _mediator.SendAsync(
                new UpdateInvestigationCommand(investigation),
                cancellationToken);

            if (updateResult.IsFailure)
            {
                _logger.LogError(
                    "Unable to close active investigation {InvestigationCode} while resetting report {ReportCode}: {Error}",
                    investigation.Code,
                    reportCode,
                    updateResult.Error?.Message ?? "Unknown error");
                return Result<bool>.Failure<bool>(updateResult.Error ?? DomainErrors.InvestigationError.UpdateFailed);
            }
        }

        return Result<bool>.Success(true);
    }

    private async Task<Result<bool>> UpdateReportStatusAsync(
        string reportCode,
        ReportStatus status,
        string updatedBy,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.SendAsync(
            new UpdateReportStatusCommand(
                reportCode,
                status,
                string.IsNullOrWhiteSpace(updatedBy) ? SystemConstants.FlyPdxApiSource : updatedBy.Trim()),
            cancellationToken);

        if (result.IsFailure)
        {
            _logger.LogError(
                "Unable to update report {ReportCode} to status {Status}: {Error}",
                reportCode,
                status.Value,
                result.Error?.Message ?? "Unknown error");
        }

        return result;
    }
}