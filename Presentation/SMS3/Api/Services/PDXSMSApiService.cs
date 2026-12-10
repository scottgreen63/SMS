//-----------------------------------------------------------------------
// <copyright file="PDXSMSApiService.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: Implementation of PDXSMS external API business logic with comprehensive validation and security.
//                  Provides business logic implementation for external API operations
//                  following Clean Architecture with proper error handling and logging.
// </copyright>
//-----------------------------------------------------------------------

using SMS_Application.Common;
using SMS_Application.Services;

using SMS_Domain.Events;

using SMS3.Api.Models;
using SMS3.Configuration;
using SMS3.Configuration.Extensions;
using SMS3.Hubs.Contracts;

using System.Net;
using System.Net.Http.Headers;


namespace SMS3.Api.Services
{
    /// <summary>
    /// Implementation of PDXSMS external API business logic
    /// </summary>
    public class PDXSMSApiService : IPDXSMSApiService
    {
        private static readonly Regex[] DisallowedScriptPatterns =
        [
            new Regex(@"<\s*script[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(@"javascript\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(@"on\w+\s*=", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(@"<\s*iframe[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(@"<\s*object[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(@"<\s*embed[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)
        ];

        private readonly IBaseMediator _mediator;
        private readonly IBaseEventBus _eventBus;
        private readonly ILiveUpdatesPublisher _liveUpdatesPublisher;
        private readonly WorkflowStatusSyncService _workflowStatusSyncService;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IConfiguration _configuration;
        private readonly ILogger<PDXSMSApiService> _logger;

        private long _maxFileUploadSizeBytes => _configuration.GetMaxFileUploadSizeBytes();

        public PDXSMSApiService(
            IBaseMediator mediator,
            IBaseEventBus eventBus,
            ILiveUpdatesPublisher liveUpdatesPublisher,
            WorkflowStatusSyncService workflowStatusSyncService,
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            ILogger<PDXSMSApiService> logger)
        {
            _mediator = mediator;
            _eventBus = eventBus;
            _liveUpdatesPublisher = liveUpdatesPublisher;
            _workflowStatusSyncService = workflowStatusSyncService;
            _httpClientFactory = httpClientFactory;
            _configuration = configuration;
            _logger = logger;
        }

        public async Task<Result<PDXSMSReportStatusApiResponseV2>> GetReportStatusByTrackingIdAsync(string trackingId, HttpContext httpContext)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(trackingId))
                {
                    return Result<PDXSMSReportStatusApiResponseV2>.Failure<PDXSMSReportStatusApiResponseV2>(
                        new Error("PDXSMS.ValidationFailed", "trackingId is required"));
                }

                var trackingQuery = new GetHazardReportTrackingByTrackingCodeQuery(trackingId.Trim());
                var trackingResult = await _mediator.SendAsync(trackingQuery, CancellationToken.None);
                if (trackingResult.IsFailure || trackingResult.Value is null)
                {
                    return Result<PDXSMSReportStatusApiResponseV2>.Failure<PDXSMSReportStatusApiResponseV2>(
                        new Error("PDXSMS.NotFound", $"No report found for trackingId: {trackingId}"));
                }

                var tracking = trackingResult.Value;

                var syncResult = await _workflowStatusSyncService
                    .SyncForHazardAsync(tracking.HazardCode, "PDXSMSApiService", CancellationToken.None)
                    .ConfigureAwait(false);

                if (syncResult.IsFailure)
                {
                    _logger.LogWarning("Workflow status sync failed for TrackingId {TrackingId}: {Error}",
                        trackingId,
                        syncResult.Error?.Message ?? "Unknown error");
                }

                var hazardResult = await _mediator.SendAsync(new GetHazardByCodeQuery(new HazardID(tracking.HazardCode)), CancellationToken.None);
                var reportResult = await _mediator.SendAsync(new GetReportByCodeQuery(new ReportID(tracking.ReportCode)), CancellationToken.None);

                var reportValidationResult = await _mediator.SendAsync(new GetReportValidationByReportIdQuery(new ReportID(tracking.ReportCode)), CancellationToken.None);
                var hazardLocationsResult = await _mediator.SendAsync(new GetHazardLocationsByHazardCodeQuery(tracking.HazardCode), CancellationToken.None);
                var filesResult = await _mediator.SendAsync(new GetHazardFilesByHazardCodeQuery(tracking.HazardCode), CancellationToken.None);
                var riskAssessmentsResult = await _mediator.SendAsync(new GetRiskAssessmentsByHazardCodeQuery(new HazardID(tracking.HazardCode)), CancellationToken.None);
                var mitigationsResult = await _mediator.SendAsync(new GetMitigationsByHazardCodeQuery(tracking.HazardCode), CancellationToken.None);

                var hazard = hazardResult.IsSuccess ? hazardResult.Value : null;
                var report = reportResult.IsSuccess ? reportResult.Value : null;
                var reportValidation = reportValidationResult.IsSuccess ? reportValidationResult.Value : null;

                var latestLocation = hazardLocationsResult.IsSuccess && hazardLocationsResult.Value?.Any() == true
                    ? hazardLocationsResult.Value
                        .OrderByDescending(l => l.UpdatedDate ?? DateTime.MinValue)
                        .ThenByDescending(l => l.DateSelected)
                        .ThenByDescending(l => l.CreatedDate ?? DateTime.MinValue)
                        .FirstOrDefault()
                    : null;

                var assessments = riskAssessmentsResult.IsSuccess && riskAssessmentsResult.Value is not null
                    ? riskAssessmentsResult.Value.ToList()
                    : new List<RiskAssessment>();

                var currentRiskAssessment = assessments.FirstOrDefault(ra => ra.RiskAssessmentCategory == RiskAssessmentCategory.Technical)
                                          ?? assessments.FirstOrDefault();

                var mitigations = mitigationsResult.IsSuccess && mitigationsResult.Value is not null
                    ? mitigationsResult.Value.ToList()
                    : new List<Mitigation>();

                var currentMitigation = mitigations.FirstOrDefault();

                var hazardCategoryValue = hazard?.HazardCategory ?? string.Empty;
                var hazardTypeValue = hazard?.HazardType ?? string.Empty;
                var isHazardCategoryValidated = !string.IsNullOrWhiteSpace(hazardCategoryValue) && !string.Equals(hazardCategoryValue, HazardCategory.Default.Value, StringComparison.OrdinalIgnoreCase);
                var isHazardTypeValidated = !string.IsNullOrWhiteSpace(hazardTypeValue) && !string.Equals(hazardTypeValue, HazardType.Default.Value, StringComparison.OrdinalIgnoreCase);
                var isHazardLocationValidated = latestLocation?.IsValidated == true;

                var validationDecisionDisplay = string.Empty;
                if (!string.IsNullOrWhiteSpace(reportValidation?.ValidationDecision) && ValidationDecision.TryFromValue(reportValidation.ValidationDecision, out var validationDecision))
                {
                    validationDecisionDisplay = validationDecision?.Name ?? string.Empty;
                }

                var reportStatusDisplay = ResolveReportStatusDescription(report?.Status);
                var riskAssessmentStatusDisplay = ResolveRiskAssessmentStatusDescription(currentRiskAssessment?.Status);
                var mitigationStatusDisplay = ResolveMitigationStatusDescription(currentMitigation?.Status);

                if (string.Equals(reportValidation?.ValidationDecision?.Trim(), ValidationDecision.NotSmsRisk.Value, StringComparison.OrdinalIgnoreCase))
                {
                    reportStatusDisplay = ReportStatus.ReportCloserNonSMSRisk.Description;
                }

                var response = new PDXSMSReportStatusApiResponseV2
                {
                    TrackingId = tracking.TrackingCode,
                    ReportId = tracking.ReportCode,
                    HazardId = tracking.HazardCode,
                    IsAnonymous = report?.IsAnonymous ?? true,
                    SubmittedBy = report?.SubmittedBy ?? string.Empty,
                    SubmittedDate = report?.SubmittedDate,
                    IncidentDateTime = report?.IncidentDateTime,
                    SubmittingDepartment = report?.SubmittingDepartment ?? string.Empty,
                    SubmittingDepartmentJobFunction = report?.SubmittingDepartmentJobFunction ?? string.Empty,
                    HazardCategory = hazardCategoryValue,
                    HazardType = hazardTypeValue,
                    HazardDescription = StripHtmlForApiResponse(hazard?.Description),
                    ReportDescription = report?.Description ?? string.Empty,
                    ReportStatus = reportStatusDisplay,
                    ReportUpdatedDate = report?.UpdatedDate,
                    // HazardStatus = hazardStatusDisplay,
                    //ContactName = report?.ReportContactName ?? string.Empty,
                    //ContactCell = report?.ReportContactCell ?? string.Empty,
                    //ContactEmail = report?.ReportContactEmail ?? string.Empty,
                    //ContactCompany = report?.ReportContactCompany ?? string.Empty,
                    ReportValidationCode = reportValidation?.Code ?? string.Empty,
                    ReportValidationDecision = reportValidation?.ValidationDecision ?? string.Empty,
                    ReportValidationDecisionDisplay = validationDecisionDisplay,
                    ReportValidationDate = reportValidation?.CreatedDate,
                    IsHazardCategoryValidated = isHazardCategoryValidated,
                    IsHazardTypeValidated = isHazardTypeValidated,
                    IsHazardLocationValidated = isHazardLocationValidated,
                    HazardLocationValidationText = latestLocation is null ? "No mapped location" : (latestLocation.IsValidated ? "Validated" : "Validation Required"),
                    RiskAssessmentCode = currentRiskAssessment?.Code ?? string.Empty,
                    RiskAssessmentAssessmentType = currentRiskAssessment?.AssessmentType ?? string.Empty,
                    RiskAssessmentStatus = riskAssessmentStatusDisplay,
                    // RiskAssessmentStage = riskAssessmentStageDisplay,
                    // RiskAssessmentCurrentStep = currentRiskAssessment?.CurrentStep,
                    RiskAssessmentUpdatedDate = currentRiskAssessment?.UpdatedDate,
                    MitigationCode = currentMitigation?.Code ?? string.Empty,
                    MitigationStatus = mitigationStatusDisplay,
                    MitigationProgress = currentMitigation?.Progress,
                    MitigationUpdatedDate = currentMitigation?.UpdatedDate,
                    LocationCode = latestLocation?.Code ?? string.Empty,
                    LocationLatitude = latestLocation?.Latitude,
                    LocationLongitude = latestLocation?.Longitude,
                    LocationDescription = latestLocation?.Description ?? hazard?.LocationSubArea ?? hazard?.LocationArea ?? string.Empty,
                    LocationDateSelected = latestLocation?.DateSelected,
                    SubmittedFileCount = filesResult.IsSuccess && filesResult.Value is not null
                        ? filesResult.Value.Count()
                        : 0
                };

                return Result<PDXSMSReportStatusApiResponseV2>.Success(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error retrieving report status by tracking id: {TrackingId}", trackingId);
                return Result<PDXSMSReportStatusApiResponseV2>.Failure<PDXSMSReportStatusApiResponseV2>(
                    new Error("PDXSMS.ProcessingFailed", "An unexpected error occurred while retrieving report status."));
            }
        }

        private static string ResolveReportStatusDescription(string? statusValue)
        {
            if (string.IsNullOrWhiteSpace(statusValue))
            {
                return string.Empty;
            }

            return ReportStatus.TryFromValue(statusValue, out var status)
                ? status?.Description ?? statusValue
                : statusValue;
        }

        private static string StripHtmlForApiResponse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var withSpacing = Regex.Replace(
                text,
                "<\\s*(br|/p|/div|/li|/tr|/h[1-6])\\b[^>]*>",
                " ",
                RegexOptions.IgnoreCase);

            var noTags = Regex.Replace(withSpacing, "<[^>]+>", " ");
            var decoded = WebUtility.HtmlDecode(noTags);
            return Regex.Replace(decoded, "\\s+", " ").Trim();
        }

        private static void ValidateApiTextInputForScriptInjection(List<string> validationErrors, string fieldName, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            foreach (var pattern in DisallowedScriptPatterns)
            {
                if (!pattern.IsMatch(value))
                {
                    continue;
                }

                validationErrors.Add($"{fieldName} contains disallowed script content");
                return;
            }
        }

        private static string ResolveHazardStatusDescription(string? hazardStatusValue, string? reportStatusValue)
        {
            var normalizedHazardStatus = hazardStatusValue?.Trim() ?? string.Empty;
            var normalizedReportStatus = reportStatusValue?.Trim() ?? string.Empty;

            if (string.Equals(normalizedReportStatus, ReportStatus.ReadyForProcessing.Value, StringComparison.OrdinalIgnoreCase))
            {
                return HazardStatus.HazardValidated.Description;
            }

            if (string.Equals(normalizedReportStatus, ReportStatus.NeedsValidation.Value, StringComparison.OrdinalIgnoreCase))
            {
                return HazardStatus.HazardValidationRequired.Description;
            }

            if (string.IsNullOrWhiteSpace(normalizedHazardStatus))
            {
                return string.Empty;
            }

            return HazardStatus.FromValue(normalizedHazardStatus)?.Description ?? normalizedHazardStatus;
        }

        private static string ResolveRiskAssessmentStatusDescription(string? statusValue)
        {
            if (string.IsNullOrWhiteSpace(statusValue))
            {
                return string.Empty;
            }

            return RiskAssessmentStatus.FromValue(statusValue)?.Description ?? statusValue;
        }

        private static string ResolveRiskAssessmentStageDescription(string? stageValue)
        {
            if (string.IsNullOrWhiteSpace(stageValue))
            {
                return string.Empty;
            }

            return RiskAssessmentStage.FromValue(stageValue)?.Description ?? stageValue;
        }

        private static string ResolveMitigationStatusDescription(string? statusValue)
        {
            if (string.IsNullOrWhiteSpace(statusValue))
            {
                return string.Empty;
            }

            return MitigationStatus.FromValue(statusValue)?.Description ?? statusValue;
        }

        public async Task<Result<PDXSMSReportApiResponse>> ProcessReportSubmissionAsyncV2(PDXSMSReportApiRequestV2 request,HttpContext httpContext)
        {
            try
            {
                // Step 1: Validate request (reuse logic, but only for v2 fields)
                var validationErrors = new List<string>();
                if (string.IsNullOrEmpty(request.HazardDescription))
                    validationErrors.Add("description is required");

                if (string.IsNullOrEmpty(request.LocationDescription))
                    validationErrors.Add("location is required");

                if (request.HazardDescription?.Length > 10000)
                    validationErrors.Add("description cannot exceed 10000 characters");

                ValidateApiTextInputForScriptInjection(validationErrors, "description", request.HazardDescription);
                ValidateApiTextInputForScriptInjection(validationErrors, "location", request.LocationDescription);
                ValidateApiTextInputForScriptInjection(validationErrors, "reportContactName", request.ReportContactName);
                ValidateApiTextInputForScriptInjection(validationErrors, "reportContactCell", request.ReportContactCell);
                ValidateApiTextInputForScriptInjection(validationErrors, "reportContactEmail", request.ReportContactEmail);
                ValidateApiTextInputForScriptInjection(validationErrors, "reportContactCompany", request.ReportContactCompany);
                ValidateApiTextInputForScriptInjection(validationErrors, "reportSubmittingDepartment", request.ReportSubmittingDepartment);
                ValidateApiTextInputForScriptInjection(validationErrors, "reportSubmittingDepartmentJobFunction", request.ReportSubmittingDepartmentJobFunction);

                if (validationErrors.Any())
                {
                    var errorMessage = $"Validation failed: {string.Join(", ", validationErrors)}";
                    return Result<PDXSMSReportApiResponse>.Failure<PDXSMSReportApiResponse>(
                        new Error("PDXSMS.ValidationFailed", errorMessage));
                }

                // Step 2: Create parent report (no hazard category/type)
                var report = new Report(new ReportID("RP-0000"))
                {
                    Code = "RP-0000",
                    Name = SystemConstants.FlyPdxApiSource,
                    Description = string.Empty,
                    SubmittedBy = SystemConstants.FlyPdxApiSource,
                    SubmittedDate = request.ReportSubmittedDate ?? DateTime.Now,
                    SubmittingDepartment = request.ReportSubmittingDepartment ?? string.Empty,
                    SubmittingDepartmentJobFunction = request.ReportSubmittingDepartmentJobFunction ?? string.Empty,
                    IncidentDateTime = request.IncidentDateTime ?? DateTime.Now,
                    IsAnonymous = request.ReportIsAnonymous.GetValueOrDefault(true),
                    ReportContactName = request.ReportContactName ?? string.Empty,
                    ReportContactCell = request.ReportContactCell ?? string.Empty,
                    ReportContactEmail = request.ReportContactEmail ?? string.Empty,
                    ReportContactCompany = request.ReportContactCompany ?? string.Empty,
                    Stage = "INITIAL",
                    Status = ReportStatus.NeedsValidation,
                    CreatedBy = SystemConstants.FlyPdxApiSource,
                    CreatedDate = DateTime.Now
                };
                var reportResult = await _mediator.SendAsync(new CreateReportCommand(report), CancellationToken.None);
                if (reportResult.IsFailure)
                    return Result<PDXSMSReportApiResponse>.Failure<PDXSMSReportApiResponse>(reportResult.Error);

                var actualReportCode = reportResult.Value.Code;
                _logger.LogInformation("V2 External report created: {ReportCode}", actualReportCode);

                // Step 3: Create associated hazard (no category/type)
                var hazard = new Hazard(new HazardID("HZ-0000"))
                {
                    Code = "HZ-0000",
                    Name = SystemConstants.FlyPdxApiSource,
                    HazardTitle = string.Empty,
                    Description = request.HazardDescription ?? string.Empty,
                    HazardCategory = HazardCategory.Default.Value,
                    HazardType = HazardType.Default.Value,
                    ReportCode = actualReportCode,
                    IsInitialHazard = true,
                    Status = HazardStatus.Unknown,
                    CreatedBy = SystemConstants.FlyPdxApiSource,
                    CreatedDate = DateTime.Now
                };
                var hazardResult = await _mediator.SendAsync(new CreateHazardCommand(hazard), CancellationToken.None);
                if (hazardResult.IsFailure)
                    return Result<PDXSMSReportApiResponse>.Failure<PDXSMSReportApiResponse>(hazardResult.Error);

                var createdHazard = hazardResult.Value;
                _logger.LogInformation("V2 External hazard created: {HazardCode} for Report: {ReportCode}",
                    createdHazard.Code, actualReportCode);

                // Step 4: Create hazard location if coordinates provided
                if (request.LocationLatitude.HasValue && request.LocationLongitude.HasValue)
                {
                    var hazardLocation = new HazardLocation(new HazardLocationID("HL-0000"))
                    {
                        HazardCode = createdHazard.Code,
                        Latitude = request.LocationLatitude ?? 0,
                        Longitude = request.LocationLongitude ?? 0,
                        Description = request.LocationDescription
                        
                    };
                    await _mediator.SendAsync(new CreateHazardLocationCommand(hazardLocation), CancellationToken.None);
                }

                // Step 5: Create tracking record
                var trackingResult = await CreateTrackingAsync(createdHazard);
                if (trackingResult.IsFailure)
                    return Result<PDXSMSReportApiResponse>.Failure<PDXSMSReportApiResponse>(trackingResult.Error);

                var actualTrackingCode = trackingResult.Value.TrackingCode;
                _logger.LogInformation("V2 External tracking created: {TrackingCode}", actualTrackingCode);

                // Step 6: Process file attachments
                var (processedFiles, failedFiles) = await ProcessAttachmentsAsync(
                    request.ReportAttachments, createdHazard.Code, actualReportCode);

                await QueueHazardSubmissionNotificationAsync(
                    createdHazard,
                    request.HazardDescription,
                    request.LocationLatitude,
                    request.LocationLongitude,
                    request.LocationDescription,
                    httpContext);

                await PublishReportSubmittedLiveUpdateAsync(createdHazard, actualTrackingCode);

                // Step 7: Build success response
                var response = new PDXSMSReportApiResponse
                {
                    TrackingId = actualTrackingCode,
                    HazardId = createdHazard.Code,
                    ReportId = actualReportCode,
                    ReportSubmissionDateTime = DateTime.Now,
                    IncidentDateTime = reportResult.Value.IncidentDateTime,
                    Status = "Submitted",
                    Message = $"Confidential report submitted successfully. Tracking ID: {actualTrackingCode}",
                    ProcessedFiles = processedFiles,
                    FailedFiles = failedFiles
                };

                _logger.LogInformation("PDX SMS API v2 report submitted successfully. " +
                    "TrackingId: {TrackingId}, ReportId: {ReportId}, HazardId: {HazardId}, Files: {ProcessedFiles}/{TotalFiles}",
                    actualTrackingCode, actualReportCode, createdHazard.Code, processedFiles,
                    request.ReportAttachments?.Count ?? 0);

                return Result<PDXSMSReportApiResponse>.Success(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error processing external confidential report submission (v2)");
                return Result<PDXSMSReportApiResponse>.Failure<PDXSMSReportApiResponse>(
                    new Error("PDXSMS.ProcessingFailed", "An unexpected error occurred while processing your confidential report."));
            }
        }

        public async Task<(int ProcessedFiles, int FailedFiles)> ProcessAttachmentsAsync(
            List<FileAttachment>? attachments, 
            string hazardCode, 
            string reportCode)
        {
            var processedFiles = 0;
            var failedFiles = 0;
            var uploadedEndpoint = _configuration.GetValue<string>("HazardFileCloudStorage:UploadedEndpoint")?.Trim();

            if (attachments?.Any() != true)
                return (processedFiles, failedFiles);

            _logger.LogInformation("Processing {Count} attachments for external hazard {HazardCode}", attachments.Count, hazardCode);

            foreach (var attachment in attachments)
            {
                try
                {
                    var hasBase64Content = !string.IsNullOrWhiteSpace(attachment.Base64Content);
                    var hasFileUri = !string.IsNullOrWhiteSpace(attachment.FileUri);

                    // Must provide either uploaded bytes (base64) or a cloud/file URI
                    if (!hasBase64Content && !hasFileUri)
                    {
                        _logger.LogWarning("Skipping attachment with no Base64Content or FileUri: {FileName}", attachment.FileName);
                        failedFiles++;
                        continue;
                    }

                    byte[]? fileData = null;
                    string storageType;
                    string? filePath = null;
                    long fileSizeBytes = 0;
                    var effectiveFileName = attachment.FileName;
                    var effectiveFileType = Path.GetExtension(attachment.FileName)?.TrimStart('.') ?? "unknown";

                    // If bytes are present, treat as direct upload fallback and persist in Database storage.
                    if (hasBase64Content)
                    {
                        try
                        {
                            fileData = Convert.FromBase64String(attachment.Base64Content);
                        }
                        catch (FormatException)
                        {
                            _logger.LogWarning("Invalid base64 content for attachment: {FileName}", attachment.FileName);
                            failedFiles++;
                            continue;
                        }

                        if (fileData.Length == 0)
                        {
                            _logger.LogWarning("Skipping zero-byte base64 attachment: {FileName}", attachment.FileName);
                            failedFiles++;
                            continue;
                        }

                        storageType = "Database";
                        fileSizeBytes = fileData.Length;
                    }
                    else
                    {
                        // URI-only mode (e.g., Azure blob upload succeeded prior to API submit)
                        if (!Uri.TryCreate(attachment.FileUri, UriKind.Absolute, out _))
                        {
                            _logger.LogWarning("Invalid FileUri for attachment: {FileName} - {FileUri}", attachment.FileName, attachment.FileUri);
                            failedFiles++;
                            continue;
                        }

                        if (string.IsNullOrWhiteSpace(uploadedEndpoint))
                        {
                            _logger.LogWarning("UploadedEndpoint is not configured; rejecting URI-only attachment: {FileName}", attachment.FileName);
                            failedFiles++;
                            continue;
                        }

                        var normalizedFileUri = attachment.FileUri!.Trim();
                        var normalizedTrustedBase = uploadedEndpoint.TrimEnd('/') + "/";
                        var normalizedTrustedRoot = uploadedEndpoint.TrimEnd('/');

                        var isTrustedPath = normalizedFileUri.StartsWith(normalizedTrustedBase, StringComparison.OrdinalIgnoreCase)
                                            || string.Equals(normalizedFileUri, normalizedTrustedRoot, StringComparison.OrdinalIgnoreCase);

                        if (!isTrustedPath)
                        {
                            _logger.LogWarning("Untrusted FileUri rejected for attachment: {FileName} - {FileUri}", attachment.FileName, attachment.FileUri);
                            failedFiles++;
                            continue;
                        }

                        storageType = "Cloud";
                        filePath = normalizedFileUri;

                        if (TryGetFileNameFromUri(normalizedFileUri, out var uriFileName))
                        {
                            effectiveFileName = uriFileName;
                        }

                        if (TryGetFileTypeFromUri(normalizedFileUri, out var uriFileType))
                        {
                            effectiveFileType = uriFileType;
                        }

                        fileSizeBytes = await TryGetFileSizeBytesFromUriAsync(normalizedFileUri);
                    }

                    if (!_configuration.IsFileExtensionAllowed(effectiveFileName))
                    {
                        _logger.LogWarning("Attachment rejected by configured extension policy: {FileName}", effectiveFileName);
                        failedFiles++;
                        continue;
                    }

                    if (fileSizeBytes > _maxFileUploadSizeBytes)
                    {
                        _logger.LogWarning("Attachment exceeds configured file size limit ({FileSizeBytes} > {MaxFileUploadSizeBytes}): {FileName}", fileSizeBytes, _maxFileUploadSizeBytes, attachment.FileName);
                        failedFiles++;
                        continue;
                    }

                    // Create hazard file entity
                    var hazardFile = new HazardFile(new HazardFileID("HF-0000"))
                    {
                        Code = "HF-0000", // Database will generate actual code
                        HazardCode = hazardCode,
                        ReportCode = reportCode,
                        FileName = effectiveFileName,
                        FileType = effectiveFileType,
                        ContentType = attachment.ContentType ?? "application/octet-stream",
                        FileSizeBytes = fileSizeBytes,
                        StorageType = storageType,
                        FilePath = filePath,
                        FileData = fileData,
                        UploadedBy = SystemConstants.FlyPdxApiSource,
                        UploadedDate = DateTime.Now,
                        IsActive = true,
                        IsConfidential = true,
                        CreatedBy = SystemConstants.FlyPdxApiSource,
                        CreatedDate = DateTime.Now
                    };

                    var createFileCommand = new CreateHazardFileCommand(hazardFile);
                    var fileResult = await _mediator.SendAsync(createFileCommand, CancellationToken.None);

                    if (fileResult.IsSuccess)
                    {
                        processedFiles++;
                        _logger.LogInformation("Processed attachment: {FileName} (StorageType={StorageType}, Size={Size} bytes)",
                            attachment.FileName, storageType, fileSizeBytes);
                    }
                    else
                    {
                        failedFiles++;
                        _logger.LogWarning("Failed to save attachment: {FileName}. Error: {Error}", 
                            attachment.FileName, fileResult.Error?.Message);
                    }
                }
                catch (Exception fileEx)
                {
                    failedFiles++;
                    _logger.LogWarning(fileEx, "Exception processing attachment: {FileName}", attachment.FileName);
                }
            }

            _logger.LogInformation("File processing completed: {Processed} successful, {Failed} failed", 
                processedFiles, failedFiles);

            return (processedFiles, failedFiles);
        }

        private static bool TryGetFileNameFromUri(string fileUri, out string fileName)
        {
            fileName = string.Empty;

            if (!Uri.TryCreate(fileUri, UriKind.Absolute, out var parsedUri))
            {
                return false;
            }

            var decodedPath = Uri.UnescapeDataString(parsedUri.AbsolutePath ?? string.Empty);
            if (string.IsNullOrWhiteSpace(decodedPath))
            {
                return false;
            }

            var segments = decodedPath
                .Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(segment => segment.Trim())
                .Where(segment => !string.IsNullOrWhiteSpace(segment))
                .ToList();

            if (segments.Count == 0)
            {
                return false;
            }

            var guidSegment = segments.FirstOrDefault(segment => Guid.TryParse(segment, out _));
            var leafSegment = segments[^1];

            if (!string.IsNullOrWhiteSpace(guidSegment))
            {
                fileName = Guid.TryParse(guidSegment, out var parsedGuid)
                    ? parsedGuid.ToString("D").ToUpperInvariant()
                    : guidSegment.ToUpperInvariant();
                return true;
            }

            var candidate = Path.GetFileName(leafSegment);
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return false;
            }

            fileName = candidate;
            return true;
        }

        private static bool TryGetFileTypeFromUri(string fileUri, out string fileType)
        {
            fileType = string.Empty;

            if (!Uri.TryCreate(fileUri, UriKind.Absolute, out var parsedUri))
            {
                return false;
            }

            var leafSegment = Path.GetFileName(Uri.UnescapeDataString(parsedUri.AbsolutePath ?? string.Empty));
            if (string.IsNullOrWhiteSpace(leafSegment))
            {
                return false;
            }

            var extension = Path.GetExtension(leafSegment)?.TrimStart('.');
            if (string.IsNullOrWhiteSpace(extension))
            {
                return false;
            }

            fileType = extension;
            return true;
        }

        private async Task<long> TryGetFileSizeBytesFromUriAsync(string fileUri)
        {
            try
            {
                using var httpClient = _httpClientFactory.CreateClient();

                using var headRequest = new HttpRequestMessage(HttpMethod.Head, fileUri);
                headRequest.Version = HttpVersion.Version11;
                headRequest.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;

                using var headResponse = await httpClient.SendAsync(headRequest, HttpCompletionOption.ResponseHeadersRead);
                if (headResponse.IsSuccessStatusCode
                    && headResponse.Content.Headers.ContentLength is long headContentLength
                    && headContentLength >= 0)
                {
                    return headContentLength;
                }

                if (headResponse.StatusCode == HttpStatusCode.MethodNotAllowed
                    || !headResponse.Content.Headers.ContentLength.HasValue)
                {
                    using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, fileUri);
                    rangeRequest.Headers.Range = new RangeHeaderValue(0, 0);
                    rangeRequest.Version = HttpVersion.Version11;
                    rangeRequest.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;

                    using var rangeResponse = await httpClient.SendAsync(rangeRequest, HttpCompletionOption.ResponseHeadersRead);
                    if (rangeResponse.Content.Headers.ContentRange?.Length is long totalLength && totalLength >= 0)
                    {
                        return totalLength;
                    }

                    if (rangeResponse.IsSuccessStatusCode
                        && rangeResponse.Content.Headers.ContentLength is long rangeContentLength
                        && rangeContentLength >= 0)
                    {
                        return rangeContentLength;
                    }
                }

                _logger.LogWarning(
                    "Could not derive attachment file size from URI. FileUri={FileUri}; HeadStatusCode={StatusCode}",
                    fileUri,
                    (int)headResponse.StatusCode);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to derive attachment file size from URI. FileUri={FileUri}", fileUri);
            }

            return 0;
        }

        #region Private Helper Methods

        private async Task QueueHazardSubmissionNotificationAsync(
            Hazard createdHazard,
            string? hazardDescription,
            decimal? latitude,
            decimal? longitude,
            string? locationDescription,
            HttpContext httpContext)
        {
            var notificationsEnabled = _configuration.GetValue<bool?>("NotificationEvents:HazardSubmissionNotification:Enabled") ?? true;
            if (!notificationsEnabled)
            {
                _logger.LogInformation("API hazard submission notification skipped because HazardSubmissionNotification is disabled.");
                return;
            }

            var recipientGroups = _configuration.GetSection("NotificationEvents:HazardSubmissionNotification:Recipients:Groups").Get<string[]>()
                                 ?? Array.Empty<string>();

            var validRecipientGroups = recipientGroups
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!validRecipientGroups.Any())
            {
                _logger.LogWarning("API hazard submission notification skipped because no recipient groups are configured.");
                return;
            }

            var configuredMode = _configuration.GetValue<string>("NotificationEvents:HazardSubmissionNotification:Channels:Email:ExecutionMode");
            var executionMode = Enum.TryParse<EventExecutionMode>(configuredMode, ignoreCase: true, out var parsedMode)
                ? parsedMode
                : EventExecutionMode.Manual;

            var geoLocation = latitude.HasValue && longitude.HasValue
                ? $"{latitude.Value:F6}, {longitude.Value:F6}"
                : "N/A";

            var normalizedLocationDescription = string.IsNullOrWhiteSpace(locationDescription)
                ? "N/A"
                : locationDescription.Trim();

            var baseUri = $"{httpContext.Request.Scheme}://{httpContext.Request.Host}";
            var subject = $"SMS Hazard Report Submitted - {createdHazard.ReportCode} / {createdHazard.Code}";
            var body = BuildHazardSubmissionNotificationEmailHtml(
                baseUri,
                createdHazard,
                hazardDescription,
                geoLocation,
                normalizedLocationDescription);

            var emailEvent = new EmailNotificationEvent(
                toRecipients: validRecipientGroups,
                subject: subject,
                body: body,
                isHtmlContent: true,
                reportId: createdHazard.ReportCode,
                workflowType: "HazardSubmissionNotification",
                relatedEntityType: "Report",
                relatedEntityId: createdHazard.ReportCode,
                emailMetadata: new Dictionary<string, object>
                {
                    { "HazardCode", createdHazard.Code },
                    { "ReportCode", createdHazard.ReportCode ?? string.Empty },
                    { "GeoLocation", geoLocation },
                    { "LocationDescription", normalizedLocationDescription }
                });

            var publishResult = await _eventBus.PublishIntegrationEventAsync(emailEvent, executionMode).ConfigureAwait(false);
            if (publishResult.IsFailure)
            {
                _logger.LogWarning(
                    "Failed to queue API hazard submission notification for report {ReportCode}: {Error}",
                    createdHazard.ReportCode,
                    publishResult.Error?.Message ?? "Unknown publish error");
                return;
            }

            _logger.LogInformation(
                "Queued API hazard submission notification for report {ReportCode} using execution mode {ExecutionMode}.",
                createdHazard.ReportCode,
                executionMode);

            //await QueueHazardStatusEscalationNotificationAsync(
            //    createdHazard,
            //    baseUri,
            //    hazardDescription,
            //    geoLocation,
            //    normalizedLocationDescription,
            //    validRecipientGroups);
        }

        private async Task PublishReportSubmittedLiveUpdateAsync(Hazard createdHazard, string trackingCode)
        {
            try
            {
                var envelope = new LiveUpdateEnvelope
                {
                    EventName = LiveUpdateEventNames.RecordCreated,
                    SourceModule = "API",
                    OccurredOn = DateTime.Now,
                    ActorUserCode = SystemConstants.FlyPdxApiSource,
                    Severity = "Info",
                    Message = $"New API report submitted: {createdHazard.ReportCode}",
                    EntityType = "Report",
                    EntityCode = createdHazard.ReportCode
                };

                await _liveUpdatesPublisher.PublishToApplicationUsersAsync(envelope);

                _logger.LogInformation(
                    "Published live update {EventName} for Report {ReportCode} / Hazard {HazardCode} / Tracking {TrackingCode}",
                    LiveUpdateEventNames.RecordCreated,
                    createdHazard.ReportCode,
                    createdHazard.Code,
                    trackingCode);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish API live update for report {ReportCode}", createdHazard.ReportCode);
            }
        }

        //private async Task QueueHazardStatusEscalationNotificationAsync(
        //    Hazard createdHazard,
        //    string baseUri,
        //    string? hazardDescription,
        //    string geoLocation,
        //    string locationDescription,
        //    List<string> validRecipientGroups)
        //{
        //    var enabled = _configuration.GetValue<bool?>("NotificationEvents:HazardReportInactionNotifications:Enabled") ?? true;
        //    if (!enabled)
        //    {
        //        return;
        //    }

        //    var thresholdHours = _configuration.GetValue<int?>("NotificationEvents:HazardReportInactionNotifications:Schedule:StatusEscalationThresholdHours") ?? 48;
        //    if (thresholdHours <= 0)
        //    {
        //        thresholdHours = 48;
        //    }

        //    var dueDate = DateTime.Now.AddHours(thresholdHours);

        //    var configuredMode = _configuration.GetValue<string>("NotificationEvents:HazardReportInactionNotifications:Channels:Email:ExecutionMode");
        //    var executionMode = Enum.TryParse<EventExecutionMode>(configuredMode, ignoreCase: true, out var parsedMode)
        //        ? parsedMode
        //        : EventExecutionMode.Manual;

        //    var subject = $"SMS Hazard Report Inaction Check - {createdHazard.ReportCode} / {createdHazard.Code}";
        //    var body = BuildHazardStatusEscalationEmailHtml(
        //        baseUri,
        //        createdHazard,
        //        hazardDescription,
        //        geoLocation,
        //        locationDescription,
        //        dueDate,
        //        thresholdHours);

        //    var escalationEvent = new EmailNotificationEvent(
        //        toRecipients: validRecipientGroups,
        //        subject: subject,
        //        body: body,
        //        isHtmlContent: true,
        //        reportId: createdHazard.ReportCode,
        //        workflowType: "HazardReportInactionNotifications",
        //        relatedEntityType: "Report",
        //        relatedEntityId: createdHazard.ReportCode,
        //        scheduledDelivery: dueDate,
        //        emailMetadata: new Dictionary<string, object>
        //        {
        //            { "HazardCode", createdHazard.Code },
        //            { "ReportCode", createdHazard.ReportCode ?? string.Empty },
        //            { "ExpectedStatus", ReportStatus.ReadyForProcessing.Value },
        //            { "StatusCheckDue", dueDate.ToString("O") },
        //            { "StatusEscalationThresholdHours", thresholdHours },
        //            { "GeoLocation", geoLocation },
        //            { "LocationDescription", locationDescription }
        //        });

        //    var publishResult = await _eventBus.PublishIntegrationEventAsync(escalationEvent, executionMode);
        //    if (publishResult.IsFailure)
        //    {
        //        _logger.LogWarning(
        //            "Failed to queue hazard status escalation notification for report {ReportCode}: {Error}",
        //            createdHazard.ReportCode,
        //            publishResult.Error?.Message ?? "Unknown publish error");
        //    }
        //}

        private static string BuildHazardSubmissionNotificationEmailHtml(
            string baseUri,
            Hazard createdHazard,
            string? hazardDescription,
            string geoLocation,
            string locationDescription)
        {
            var logoUrl = $"{baseUri.TrimEnd('/')}/images/PDX_SMSEmailLogo.png";

            return SMSEmailTemplateBuilder.BuildStandardEmail(
                title: "Hazard Report Submission Notification",
                introHtml: "A new hazard report has been submitted through the API and is ready for review.",
                summaryFields:
                [
                    new SMSEmailField { Label = "Report ID", Value = createdHazard.ReportCode ?? string.Empty },
                    new SMSEmailField { Label = "Hazard ID", Value = createdHazard.Code }
                ],
                sections:
                [
                    new SMSEmailSection
                    {
                        Title = "Hazard Details",
                        Fields =
                        [
                            new SMSEmailField { Label = "Hazard Description", Value = hazardDescription ?? string.Empty, IsFullWidth = true },
                            new SMSEmailField { Label = "Geo Location", Value = geoLocation },
                            new SMSEmailField { Label = "Location Description", Value = locationDescription, IsFullWidth = true }
                        ]
                    }
                ],
                footerHtml: "This notification was generated by SMS3 API hazard report submission workflow.",
                logoUrl: logoUrl);
        }

        private static string BuildHazardStatusEscalationEmailHtml(
            string baseUri,
            Hazard createdHazard,
            string? hazardDescription,
            string geoLocation,
            string locationDescription,
            DateTime dueDate,
            int thresholdHours)
        {
            var logoUrl = $"{baseUri.TrimEnd('/')}/images/PDX_SMSEmailLogo.png";

            return SMSEmailTemplateBuilder.BuildStandardEmail(
                title: "Hazard Report Notification",
                introHtml: $"This is a notification generated at submission time. The Report/Hazard statis is <strong>{ReportStatus.NeedsValidation.Value}</strong>.",
                summaryFields:
                [
                    new SMSEmailField { Label = "Report ID", Value = createdHazard.ReportCode ?? string.Empty },
                    new SMSEmailField { Label = "Hazard ID", Value = createdHazard.Code },
                    new SMSEmailField { Label = "Report Status Checkpoint ", Value = dueDate.ToString("yyyy-MM-dd HH:mm:ss") }
                ],
                sections:
                [
                    new SMSEmailSection
                    {
                        Title = "Hazard Details",
                        Fields =
                        [
                            new SMSEmailField { Label = "Hazard Description", Value = hazardDescription ?? string.Empty, IsFullWidth = true },
                            new SMSEmailField { Label = "Geo Location", Value = geoLocation },
                            new SMSEmailField { Label = "Location Description", Value = locationDescription, IsFullWidth = true }
                        ]
                    }
                ],
                footerHtml: $"Status escalation threshold: {thresholdHours} hour(s).",
                logoUrl: logoUrl);
        }

        private async Task<Result<HazardReportTracking>> CreateTrackingAsync(Hazard hazard)
        {
            var hazardReportTracking = new HazardReportTracking(new HazardReportTrackingID("HT-TEMP"))
            {
                HazardCode = hazard.Code,
                ReportCode = hazard.ReportCode,
                TrackingCode = "HT-0000" // Database will generate actual tracking code
            };

            return await _mediator.SendAsync(new CreateHazardReportTrackingCommand(hazardReportTracking), CancellationToken.None);
        }

        #endregion
    }
}

