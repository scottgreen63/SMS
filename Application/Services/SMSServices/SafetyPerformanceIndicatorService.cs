//-----------------------------------------------------------------------
// <copyright file="SafetyPerformanceIndicatorService.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: Application service providing business logic operations for SMS domain entities.
//                  Provides business logic operations and coordinates domain entities
//                  through the CQRS pattern via Mediator services.
// </copyright>
//-----------------------------------------------------------------------

using Microsoft.Extensions.Logging;
using SMS_Application.Interfaces;
using SMS_Application.Queries;
using SMS_Domain.Entities;

namespace SMS_Application.Services;

/// <summary>
/// Application service for Safety Performance Indicator business operations
/// Provides high-level business logic and coordination between domain and infrastructure
/// </summary>
public class SafetyPerformanceIndicatorService : ISafetyPerformanceIndicatorService
{
    private readonly SafetyPerformanceIndicatorDataService _dataService;
    private readonly ILogger<SafetyPerformanceIndicatorService> _logger;

    public SafetyPerformanceIndicatorService(
        SafetyPerformanceIndicatorDataService dataService,
        ILogger<SafetyPerformanceIndicatorService> logger)
    {
        _dataService = dataService ?? throw new ArgumentNullException(nameof(dataService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    #region ISafetyPerformanceIndicatorService Implementation

    /// <summary>
    /// Creates a new safety performance indicator
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> CreateSafetyPerformanceIndicatorAsync(SafetyPerformanceIndicator spi, CancellationToken ct = default)
    {
        try
        {
            if (spi is null)
            {
                _logger.LogApplicationError("CreateSafetyPerformanceIndicatorAsync received null SPI");
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NullOrEmpty);
            }

            _logger.LogApplicationInformation("Creating safety performance indicator: {Name} (Code: {Code})", spi.Name, spi.Code);
            return await _dataService.CreateSafetyPerformanceIndicatorAsync(spi, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Unexpected error creating safety performance indicator");
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.CreateFailed);
        }
    }

    /// <summary>
    /// Gets safety performance indicator by ID
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> GetSafetyPerformanceIndicatorByIdAsync(SafetyPerformanceIndicatorID code, CancellationToken ct = default)
    {
        try
        {
            if (code is null)
            {
                _logger.LogApplicationError("GetSafetyPerformanceIndicatorByIdAsync received null Code");
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NullOrEmpty);
            }

            _logger.LogApplicationInformation("Retrieving safety performance indicator with Code: {Code}", code.Value);
            return await _dataService.GetSafetyPerformanceIndicatorByCodeAsync(code.Value, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Unexpected error retrieving safety performance indicator with Code: {Code}", code?.Value);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NotFound);
        }
    }

    /// <summary>
    /// Gets safety performance indicator by code
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> GetSafetyPerformanceIndicatorByCodeAsync(string code, CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                _logger.LogApplicationError("GetSafetyPerformanceIndicatorByCodeAsync received null or empty code");
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NullOrEmpty);
            }

            _logger.LogApplicationInformation("Retrieving safety performance indicator with Code: {Code}", code);
            return await _dataService.GetSafetyPerformanceIndicatorByCodeAsync(code, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Unexpected error retrieving safety performance indicator with Code: {Code}", code);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NotFound);
        }
    }

    /// <summary>
    /// Gets all safety performance indicators
    /// </summary>
    public async Task<Result<IEnumerable<SafetyPerformanceIndicator>>> GetAllSafetyPerformanceIndicatorsAsync(CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Retrieving all safety performance indicators");
            var result = await _dataService.GetAllSafetyPerformanceIndicatorsAsync(ct);
            
            if (result.IsSuccess)
            {
                return Result<IEnumerable<SafetyPerformanceIndicator>>.Success(result.Value.AsEnumerable());
            }
            else
            {
                return Result<IEnumerable<SafetyPerformanceIndicator>>.Failure<IEnumerable<SafetyPerformanceIndicator>>(result.Error);
            }
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Unexpected error retrieving all safety performance indicators");
            return Result<IEnumerable<SafetyPerformanceIndicator>>.Failure<IEnumerable<SafetyPerformanceIndicator>>(DomainErrors.SPIError.NotFound);
        }
    }

    /// <summary>
    /// Updates an existing safety performance indicator
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> UpdateSafetyPerformanceIndicatorAsync(SafetyPerformanceIndicator spi, CancellationToken ct = default)
    {
        try
        {
            if (spi is null)
            {
                _logger.LogApplicationError("UpdateSafetyPerformanceIndicatorAsync received null SPI");
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NullOrEmpty);
            }

            _logger.LogApplicationInformation("Updating safety performance indicator with ID: {Id}", spi.Id);
            return await _dataService.UpdateSafetyPerformanceIndicatorAsync(spi, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Unexpected error updating safety performance indicator with ID: {Id}", spi?.Id);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.UpdateFailed);
        }
    }

    /// <summary>
    /// Deletes a safety performance indicator
    /// </summary>
    public async Task<Result<bool>> DeleteSafetyPerformanceIndicatorAsync(SafetyPerformanceIndicatorID id, CancellationToken ct = default)
    {
        try
        {
            if (id is null)
            {
                _logger.LogApplicationError("DeleteSafetyPerformanceIndicatorAsync received null ID");
                return Result<bool>.Failure<bool>(DomainErrors.SPIError.NullOrEmpty);
            }

            _logger.LogApplicationInformation("Deleting safety performance indicator with ID: {Id}", id.Value);
            return await _dataService.DeleteSafetyPerformanceIndicatorAsync(id, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Unexpected error deleting safety performance indicator with ID: {Id}", id?.Value);
            return Result<bool>.Failure<bool>(DomainErrors.SPIError.DeleteFailed);
        }
    }

    /// <summary>
    /// Adds a data point to an SPI
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> AddSPIDataPointAsync(string spiCode, SPIDataPoint dataPoint, CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(spiCode) || dataPoint is null)
            {
                _logger.LogApplicationError("AddSPIDataPointAsync received null or empty parameters");
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NullOrEmpty);
            }

            _logger.LogApplicationInformation("Adding data point to SPI: {SPICode} - Value: {Value}, Date: {Date}", 
                spiCode, dataPoint.Value, dataPoint.MeasurementDate);

            // First verify the SPI exists
            var spiResult = await GetSafetyPerformanceIndicatorByCodeAsync(spiCode, ct);
            if (spiResult.IsFailure)
            {
                _logger.LogApplicationError("SPI not found with code: {SPICode}", spiCode);
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(spiResult.Error);
            }

            var spi = spiResult.Value;
            _logger.LogApplicationInformation("Found SPI: {SPIName} (ID: {SPIId}) for data point addition", spi.Name, spi.Id.Value);

            // Use Infrastructure's specialized AddSPIDataPointAsync method
            // Pass the SPI's database ID (like "3", "4", etc.) not the Code (like "PI-0007")
            _logger.LogApplicationInformation("Calling Infrastructure AddSPIDataPointAsync with SPI ID: {SPIId}", spi.Id.Value);
            var dataPointResult = await _dataService.AddSPIDataPointAsync(spi.Id.Value, dataPoint, ct);

            if (dataPointResult.IsSuccess)
            {
                _logger.LogApplicationInformation("Successfully added data point to SPI: {SPICode} - DataPoint ID: {DataPointId}", 
                    spiCode, dataPointResult.Value.Id.Value);

                // Return the updated SPI (get fresh copy with new data point)
                return await GetSafetyPerformanceIndicatorByCodeAsync(spiCode, ct);
            }
            else
            {
                _logger.LogApplicationError("Failed to add data point to SPI: {SPICode} - Error: {Error}", 
                    spiCode, dataPointResult.Error?.Message);
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(dataPointResult.Error);
            }
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Unexpected error adding data point to SPI: {SPICode}", spiCode);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.UpdateFailed);
        }
    }

    /// <summary>
    /// Updates an SPI data point
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> UpdateSPIDataPointAsync(SPIDataPoint dataPoint, CancellationToken ct = default)
    {
        try
        {
            if (dataPoint is null)
            {
                _logger.LogApplicationError("UpdateSPIDataPointAsync received null data point");
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NullOrEmpty);
            }

            _logger.LogApplicationInformation("Updating SPI data point: {Code}", dataPoint.Code);

            // Get the SPI that contains this data point
            var spiResult = await GetSafetyPerformanceIndicatorByCodeAsync(dataPoint.SPIId, ct);
            if (spiResult.IsFailure)
            {
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(spiResult.Error);
            }

            var spi = spiResult.Value;

            // Update the data point
            var existingDataPoint = spi.DataPoints?.FirstOrDefault(dp => dp.Code == dataPoint.Code);
            if (existingDataPoint != null)
            {
                var index = spi.DataPoints.IndexOf(existingDataPoint);
                spi.DataPoints[index] = dataPoint;
            }

            // Update the SPI
            return await UpdateSafetyPerformanceIndicatorAsync(spi, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Unexpected error updating SPI data point: {Code}", dataPoint?.Code);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.UpdateFailed);
        }
    }

    /// <summary>
    /// Deletes an SPI data point
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> DeleteSPIDataPointAsync(string dataPointCode, CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dataPointCode))
            {
                _logger.LogApplicationError("DeleteSPIDataPointAsync received null or empty data point code");
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NullOrEmpty);
            }

            _logger.LogApplicationInformation("Deleting SPI data point: {Code}", dataPointCode);

            // Get all SPIs and find the one containing the data point
            var allSPIsResult = await GetAllSafetyPerformanceIndicatorsAsync(ct);
            if (allSPIsResult.IsFailure)
            {
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(allSPIsResult.Error);
            }

            var targetSPI = allSPIsResult.Value?.FirstOrDefault(spi => 
                spi.DataPoints?.Any(dp => dp.Code == dataPointCode) == true);

            if (targetSPI == null)
            {
                _logger.LogApplicationWarning("Data point {Code} not found in any SPI", dataPointCode);
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.NotFound);
            }

            // Remove the data point
            var dataPointToRemove = targetSPI.DataPoints.FirstOrDefault(dp => dp.Code == dataPointCode);
            if (dataPointToRemove != null)
            {
                targetSPI.DataPoints.Remove(dataPointToRemove);
            }

            // Update the SPI
            return await UpdateSafetyPerformanceIndicatorAsync(targetSPI, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Unexpected error deleting SPI data point: {Code}", dataPointCode);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.DeleteFailed);
        }
    }

    #endregion

    /// <summary>
    /// Updates SPI configuration with business validation
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> UpdateConfigurationAsync(
        string spiId, string name, string description, string indicatorType,
        string measurementUnit, string measurementFrequency, string calculationMethod,
        string dataSource, string updatedBy, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Updating SPI configuration for ID: {Id}", spiId);

            // Get existing SPI
            var existingResult = await _dataService.GetSafetyPerformanceIndicatorByCodeAsync(spiId, ct);
            if (existingResult.IsFailure)
            {
                return existingResult;
            }

            var spi = existingResult.Value;

            // Map string values to enum types
            var spiType = SMSSafetyPerformanceIndicatorType.GetAllValues().FirstOrDefault(t =>
                t.Value.Equals(indicatorType, StringComparison.OrdinalIgnoreCase)) ?? SMSSafetyPerformanceIndicatorType.IncidentRate;

            var frequency = SPIMeasurementFrequency.GetAllValues().FirstOrDefault(f =>
                f.Value.Equals(measurementFrequency, StringComparison.OrdinalIgnoreCase)) ?? SPIMeasurementFrequency.Monthly;

            // Update configuration using domain method
            var updateResult = spi.UpdateConfiguration(name, description, spiType, measurementUnit, frequency, updatedBy);
            if (updateResult.IsFailure)
            {
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(updateResult.Error);
            }

            // Set additional properties
            spi.CalculationMethod = calculationMethod;
            spi.DataSource = dataSource;

            // Save to database
            return await _dataService.UpdateSafetyPerformanceIndicatorAsync(spi, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error updating SPI configuration for ID: {Id}", spiId);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.UpdateFailed);
        }
    }

    /// <summary>
    /// Sets SPI targets with validation
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> SetTargetsAsync(
        string spiId, decimal? targetValue, decimal? acceptableRange,
        decimal? warningThreshold, decimal? criticalThreshold, string updatedBy, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Setting SPI targets for ID: {Id}", spiId);

            // Get existing SPI
            var existingResult = await _dataService.GetSafetyPerformanceIndicatorByCodeAsync(spiId, ct);
            if (existingResult.IsFailure)
            {
                return existingResult;
            }

            var spi = existingResult.Value;

            // Update targets using domain method
            var updateResult = spi.SetTargets(targetValue, acceptableRange, warningThreshold, criticalThreshold, updatedBy);
            if (updateResult.IsFailure)
            {
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(updateResult.Error);
            }

            // Save to database
            return await _dataService.UpdateSafetyPerformanceIndicatorAsync(spi, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error setting SPI targets for ID: {Id}", spiId);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.TargetUpdateFailed);
        }
    }

    /// <summary>
    /// Updates SPI status
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> UpdateStatusAsync(
        string spiId, string status, string updatedBy, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Updating SPI status for ID: {Id} to {Status}", spiId, status);

            // Get existing SPI
            var existingResult = await _dataService.GetSafetyPerformanceIndicatorByCodeAsync(spiId, ct);
            if (existingResult.IsFailure)
            {
                return existingResult;
            }

            var spi = existingResult.Value;

            // Map string to enum
            var spiStatus = SPIStatus.GetAllValues().FirstOrDefault(s =>
                s.Value.Equals(status, StringComparison.OrdinalIgnoreCase)) ?? SPIStatus.Active;

            // Update status using domain method
            var updateResult = spi.UpdateStatus(spiStatus, updatedBy);
            if (updateResult.IsFailure)
            {
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(updateResult.Error);
            }

            // Save to database
            return await _dataService.UpdateSafetyPerformanceIndicatorAsync(spi, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error updating SPI status for ID: {Id}", spiId);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.StatusUpdateFailed);
        }
    }

    /// <summary>
    /// Adds data point to SPI
    /// </summary>
    //public async Task<Result<SafetyPerformanceIndicator>> AddDataPointAsync(
    //    string spiId, decimal value, DateTime measurementDate, string dataSource,
    //    string enteredBy, string? notes = null, CancellationToken ct = default)
    //{
    //    try
    //    {
    //        _logger.LogApplicationInformation("Adding data point to SPI ID: {Id}, Value: {Value}", spiId, value);

    //        // Get existing SPI
    //        var existingResult = await _dataService.GetSafetyPerformanceIndicatorByCodeAsync(spiId, ct);
    //        if (existingResult.IsFailure)
    //        {
    //            return existingResult;
    //        }

    //        var spi = existingResult.Value;

    //        // Add data point using domain method
    //        var addResult = _dataService.AddSPIDataPointAsync(spi.Code,       //spi.AddDataPoint(value, measurementDate, dataSource, enteredBy);
    //        if (addResult.IsFailure)
    //        {
    //            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(addResult.Error);
    //        }

    //        // Set notes if provided
    //        if (!string.IsNullOrEmpty(notes) && spi.DataPoints.Any())
    //        {
    //            spi.DataPoints.Last().Notes = notes;
    //        }

    //        // Save to database
    //        return await _dataService.UpdateSafetyPerformanceIndicatorAsync(spi, ct);
    //    }
    //    catch (Exception ex)
    //    {
    //        _logger.LogApplicationError(ex, "Error adding data point to SPI ID: {Id}", spiId);
    //        return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.DataPointAddFailed);
    //    }
    //}

    /// <summary>
    /// Schedules SPI review
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> ScheduleReviewAsync(
        string spiId, DateTime reviewDate, string scheduledBy, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Scheduling SPI review for ID: {Id}", spiId);

            // Get existing SPI
            var existingResult = await _dataService.GetSafetyPerformanceIndicatorByCodeAsync(spiId, ct);
            if (existingResult.IsFailure)
            {
                return existingResult;
            }

            var spi = existingResult.Value;

            // Schedule review using domain method
            var scheduleResult = spi.ScheduleReview(reviewDate, scheduledBy);
            if (scheduleResult.IsFailure)
            {
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(scheduleResult.Error);
            }

            // Save to database
            return await _dataService.UpdateSafetyPerformanceIndicatorAsync(spi, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error scheduling SPI review for ID: {Id}", spiId);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.ReviewScheduleFailed);
        }
    }

    /// <summary>
    /// Completes SPI review
    /// </summary>
    public async Task<Result<SafetyPerformanceIndicator>> CompleteReviewAsync(
        string spiId, string reviewNotes, DateTime? nextReviewDate, string reviewedBy, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Completing SPI review for ID: {Id}", spiId);

            // Get existing SPI
            var existingResult = await _dataService.GetSafetyPerformanceIndicatorByCodeAsync(spiId, ct);
            if (existingResult.IsFailure)
            {
                return existingResult;
            }

            var spi = existingResult.Value;

            // Complete review using domain method
            var reviewResult = spi.CompleteReview(reviewNotes, nextReviewDate, reviewedBy);
            if (reviewResult.IsFailure)
            {
                return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(reviewResult.Error);
            }

            // Save to database
            return await _dataService.UpdateSafetyPerformanceIndicatorAsync(spi, ct);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error completing SPI review for ID: {Id}", spiId);
            return Result<SafetyPerformanceIndicator>.Failure<SafetyPerformanceIndicator>(DomainErrors.SPIError.ReviewCompletionFailed);
        }
    }

    /// <summary>
    /// Gets SPI trend analysis
    /// </summary>
    public async Task<Result<List<SPITrendAnalysis>>> GetTrendAnalysisAsync(
        List<string>? spiIds = null, int periods = 12, DateTime? endDate = null, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Getting SPI trend analysis");

            // Get SPIs
            var allSpisResult = await _dataService.GetAllSafetyPerformanceIndicatorsAsync(ct);
            if (allSpisResult.IsFailure)
            {
                return Result<List<SPITrendAnalysis>>.Failure<List<SPITrendAnalysis>>(allSpisResult.Error);
            }

            var spis = allSpisResult.Value.ToList();

            if (spiIds?.Any() == true)
            {
                spis = spis.Where(spi => spiIds.Contains(spi.Code)).ToList();
            }

            return Result<List<SPITrendAnalysis>>.Success(await GenerateTrendAnalysisAsync(spis, periods, endDate, ct));
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error getting SPI trend analysis");
            return Result<List<SPITrendAnalysis>>.Failure<List<SPITrendAnalysis>>(DomainErrors.SPIError.NotFound);
        }
    }

    /// <summary>
    /// Gets SPI performance summary
    /// </summary>
    public async Task<Result<SPIPerformanceSummary>> GetPerformanceSummaryAsync(
        DateTime startDate, DateTime endDate, List<string>? departmentFilters = null,
        List<string>? typeFilters = null, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Getting SPI performance summary");

            // TODO: Replace with CQRS query when needed
            _logger.LogApplicationWarning("GetPerformanceSummaryAsync temporarily returns empty data - use CQRS queries instead");

            return Result<SPIPerformanceSummary>.Success(new SPIPerformanceSummary());
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error getting SPI performance summary");
            return Result<SPIPerformanceSummary>.Failure<SPIPerformanceSummary>(DomainErrors.SPIError.NotFound);
        }
    }

    /// <summary>
    /// Gets SPI alerts
    /// </summary>
    public async Task<Result<List<SPIAlert>>> GetAlertsAsync(
        List<string>? spiIds = null, bool activeAlertsOnly = true,
        DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Getting SPI alerts");

            var allSpisResult = await _dataService.GetAllSafetyPerformanceIndicatorsAsync(ct);
            if (allSpisResult.IsFailure)
            {
                return Result<List<SPIAlert>>.Failure<List<SPIAlert>>(allSpisResult.Error);
            }

            var spis = allSpisResult.Value.ToList();

            if (spiIds?.Any() == true)
            {
                spis = spis.Where(spi => spiIds.Contains(spi.Code)).ToList();
            }

            if (activeAlertsOnly)
            {
                spis = spis.Where(spi => spi.Status == SPIStatus.Active).ToList();
            }

            return Result<List<SPIAlert>>.Success(await GenerateAlertsAsync(spis, startDate, endDate, ct));
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error getting SPI alerts");
            return Result<List<SPIAlert>>.Failure<List<SPIAlert>>(DomainErrors.SPIError.NotFound);
        }
    }

    /// <summary>
    /// Gets SPI compliance status
    /// </summary>
    public async Task<Result<List<SMS_Domain.Entities.SPIComplianceStatus>>> GetComplianceStatusAsync(
        List<string>? spiIds = null, DateTime? asOfDate = null, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Getting SPI compliance status");

            var allSpisResult = await _dataService.GetAllSafetyPerformanceIndicatorsAsync(ct);
            if (allSpisResult.IsFailure)
            {
                return Result<List<SMS_Domain.Entities.SPIComplianceStatus>>.Failure<List<SMS_Domain.Entities.SPIComplianceStatus>>(allSpisResult.Error);
            }

            var spis = allSpisResult.Value.ToList();

            if (spiIds?.Any() == true)
            {
                spis = spis.Where(spi => spiIds.Contains(spi.Code)).ToList();
            }

            var complianceStatuses = spis.Select(spi =>
            {
                var currentValue = spi.GetCurrentValue();
                var lastMeasurement = spi.DataPoints?.OrderByDescending(dp => dp.MeasurementDate).FirstOrDefault();

                return new SMS_Domain.Entities.SPIComplianceStatus
                {
                    SPIId = spi.Id.Value,
                    SPIName = spi.Name,
                    InCompliance = currentValue >= spi.TargetValue,
                    ComplianceStatus = GetComplianceStatusText(spi),
                    CurrentValue = currentValue,
                    ComplianceThreshold = spi.TargetValue,
                    LastMeasurementDate = lastMeasurement?.MeasurementDate,
                    DaysWithoutData = lastMeasurement != null ? (int)(DateTime.Now - lastMeasurement.MeasurementDate).TotalDays : 9999
                };
            }).ToList();

            return Result<List<SMS_Domain.Entities.SPIComplianceStatus>>.Success(complianceStatuses);
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error getting SPI compliance status");
            return Result<List<SMS_Domain.Entities.SPIComplianceStatus>>.Failure<List<SMS_Domain.Entities.SPIComplianceStatus>>(DomainErrors.SPIError.NotFound);
        }
    }

    /// <summary>
    /// Gets SPI review schedule
    /// </summary>
    public async Task<Result<List<SPIReviewItem>>> GetReviewScheduleAsync(
        DateTime? startDate = null, DateTime? endDate = null, bool overdueOnly = false, CancellationToken ct = default)
    {
        try
        {
            _logger.LogApplicationInformation("Getting SPI review schedule");

            var allSpisResult = await _dataService.GetAllSafetyPerformanceIndicatorsAsync(ct);
            if (allSpisResult.IsFailure)
            {
                return Result<List<SPIReviewItem>>.Failure<List<SPIReviewItem>>(allSpisResult.Error);
            }

            var spis = allSpisResult.Value.ToList();

            var reviewItems = spis
                .Where(spi => spi.NextReviewDate.HasValue)
                .Select(spi =>
                {
                    var isOverdue = spi.NextReviewDate.HasValue && spi.NextReviewDate.Value < DateTime.Now;
                    var daysOverdue = isOverdue ? (int)(DateTime.Now - spi.NextReviewDate.Value).TotalDays : 0;

                    return new SPIReviewItem
                    {
                        SPIId = spi.Id.Value,
                        SPIName = spi.Name,
                        ResponsibleDepartment = spi.ResponsibleDepartment,
                        ReviewAuthority = spi.ReviewAuthority,
                        NextReviewDate = spi.NextReviewDate,
                        LastReviewDate = spi.LastReviewDate,
                        IsOverdue = isOverdue,
                        DaysOverdue = daysOverdue,
                        Priority = GetReviewPriority(daysOverdue, spi.IsOverThreshold())
                    };
                });

            // Apply filters
            if (overdueOnly)
            {
                reviewItems = reviewItems.Where(ri => ri.IsOverdue);
            }

            if (startDate.HasValue)
            {
                reviewItems = reviewItems.Where(ri => ri.NextReviewDate >= startDate.Value);
            }

            if (endDate.HasValue)
            {
                reviewItems = reviewItems.Where(ri => ri.NextReviewDate <= endDate.Value);
            }

            return Result<List<SPIReviewItem>>.Success(reviewItems.ToList());
        }
        catch (Exception ex)
        {
            _logger.LogApplicationError(ex, "Error getting SPI review schedule");
            return Result<List<SPIReviewItem>>.Failure<List<SPIReviewItem>>(DomainErrors.SPIError.NotFound);
        }
    }

    #region Private Helper Methods

    private async Task<List<SPIAlert>> GenerateAlertsAsync(List<SafetyPerformanceIndicator> spis, DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default)
    {
        var alerts = new List<SPIAlert>();

        foreach (var spi in spis.Where(s => s.AlertsEnabled))
        {
            var latestDataPoint = spi.DataPoints?
                .OrderByDescending(dp => dp.MeasurementDate)
                .FirstOrDefault();

            if (latestDataPoint is null)
            {
                continue;
            }

            if (startDate.HasValue && latestDataPoint.MeasurementDate < startDate.Value)
            {
                continue;
            }

            if (endDate.HasValue && latestDataPoint.MeasurementDate > endDate.Value)
            {
                continue;
            }

            var currentValue = latestDataPoint.Value;
            var isCritical = spi.CriticalThreshold.HasValue && currentValue >= spi.CriticalThreshold.Value;
            var isWarning = spi.WarningThreshold.HasValue && currentValue >= spi.WarningThreshold.Value;

            if (!isCritical && !isWarning)
            {
                continue;
            }

            alerts.Add(new SPIAlert
            {
                SPIId = spi.Code,
                SPIName = spi.Name,
                AlertType = isCritical ? "Critical Threshold Exceeded" : "Warning Threshold Exceeded",
                AlertMessage = $"{spi.Name} exceeded {(isCritical ? "critical" : "warning")} threshold",
                AlertDate = latestDataPoint.MeasurementDate,
                CurrentValue = currentValue,
                ThresholdValue = isCritical
                    ? spi.CriticalThreshold ?? currentValue
                    : spi.WarningThreshold ?? currentValue,
                Severity = isCritical ? "Critical" : "Medium",
                TrendDirection = spi.GetTrendDirection().Name,
                IsAcknowledged = false
            });
        }

        alerts = alerts
            .OrderByDescending(a => a.AlertDate)
            .ToList();

        return alerts;
    }

    private async Task<List<SPITrendAnalysis>> GenerateTrendAnalysisAsync(List<SafetyPerformanceIndicator> spis, int periods = 12, DateTime? endDate = null, CancellationToken ct = default)
    {
        var trendAnalysis = new List<SPITrendAnalysis>();

        var effectiveEndDate = endDate ?? DateTime.Now;

        foreach (var spi in spis)
        {
            var relevantData = spi.DataPoints?
                .Where(dp => dp.MeasurementDate <= effectiveEndDate)
                .OrderBy(dp => dp.MeasurementDate)
                .TakeLast(Math.Max(2, periods))
                .ToList() ?? new List<SPIDataPoint>();

            if (relevantData.Count < 2)
            {
                continue;
            }

            var first = relevantData.First().Value;
            var last = relevantData.Last().Value;
            var slope = relevantData.Count > 1
                ? (last - first) / (relevantData.Count - 1)
                : 0m;

            var summaries = relevantData.Select(dp => new SPIDataPointSummary
            {
                Period = dp.Period,
                MeasurementDate = dp.MeasurementDate,
                Value = dp.Value,
                Target = spi.TargetValue,
                DataSource = dp.DataSource,
                IsVerified = dp.IsVerified,
                Notes = dp.Notes ?? string.Empty,
                VerifiedBy = dp.VerifiedBy,
                VerifiedDate = dp.VerifiedDate
            }).ToList();

            var trend = new SPITrendAnalysis
            {
                SPIId = spi.Code,
                SPIName = spi.Name,
                DataPoints = summaries,
                TrendDirection = spi.GetTrendDirection().Name,
                TrendSlope = slope,
                TrendAnalysisPeriod = $"{relevantData.First().MeasurementDate:yyyy-MM-dd} to {relevantData.Last().MeasurementDate:yyyy-MM-dd}",
                TrendConfidence = CalculateTrendConfidence(summaries, slope)
            };

            trend.ProjectedValue = trend.PredictFutureValue(1);
            trendAnalysis.Add(trend);
        }

        trendAnalysis = trendAnalysis
            .OrderBy(t => t.SPIName)
            .ToList();

        return trendAnalysis;
    }

    private string GetComplianceStatusText(SafetyPerformanceIndicator spi)
    {
        var currentValue = spi.GetCurrentValue();
        if (!currentValue.HasValue)
        {
            return "No Data";
        }

        if (spi.TargetValue.HasValue && currentValue.Value >= spi.TargetValue.Value)
        {
            return "Compliant";
        }

        if (spi.WarningThreshold.HasValue && currentValue.Value >= spi.WarningThreshold.Value)
        {
            return "At Risk";
        }

        if (spi.CriticalThreshold.HasValue && currentValue.Value >= spi.CriticalThreshold.Value)
        {
            return "Critical";
        }

        return "Non-Compliant";
    }

    private static decimal CalculateTrendConfidence(List<SPIDataPointSummary> dataPoints, decimal slope)
    {
        if (dataPoints.Count < 2)
        {
            return 0m;
        }

        var absSlope = Math.Abs(slope);
        var average = dataPoints.Average(dp => dp.Value);
        if (average == 0)
        {
            return 50m;
        }

        var normalized = Math.Min(1m, absSlope / Math.Abs(average));
        return Math.Round((0.5m + (normalized * 0.5m)) * 100m, 1);
    }

    private string GetReviewPriority(int daysOverdue, bool isOverThreshold)
    {
        if (daysOverdue > 30) return "High";
        if (daysOverdue > 0) return "Medium";
        return "Low";
    }

    #endregion
}



