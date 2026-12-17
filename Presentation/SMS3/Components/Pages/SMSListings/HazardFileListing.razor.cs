using System.Linq.Expressions;
using System.Text;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Configuration;

using SMS_Domain.Entities;
using SMS_Domain.Events;

using Microsoft.JSInterop;

using Radzen;

using SMS_Application.Interfaces;
using SMS_Application.Commands;
using SMS_Application.Queries;

using SMS_Domain.Enums;
using SMS_Domain.Errors;
using SMS_Domain.ValueObjects;

using SMS_Shared.Configuration;

using SMS3.Configuration;
using SMS3.Configuration.Extensions;
using SMS3.Components.Shared;
using SMS3.Components.Shared.UIHelpers;
using SMS3.Hubs.Contracts;

namespace SMS3.Components.Pages.SMSListings;

/// <summary>
/// Hazard File Listing Component - Enhanced with full CRUD operations and advanced filtering
/// Provides comprehensive data grid listing with view details, edit navigation, and delete functionality
/// </summary>
public partial class HazardFileListing : ComponentBase, IEventReceiver, IDisposable
{
    #region Dependencies
    [Inject] private IBaseMediator _mediator { get; set; } = default!;
    [Inject] private ILogger<HazardFileListing> _logger { get; set; } = default!;
    [Inject] private IBaseEventBus _eventBus { get; set; } = default!;
    [Inject] private INotificationHelper _notificationHelper { get; set; } = default!;
    [Inject] private DialogService _dialogService { get; set; } = default!;
    [Inject] private IJSRuntime _jsRuntime { get; set; } = default!;
    [Inject] private ICurrentUserService _currentUserService { get; set; } = default!;
    [Inject] private ILiveUpdatesPublisher _liveUpdatesPublisher { get; set; } = default!;
    [Inject] private IRecordLockLeaseCoordinator _recordLockLeaseCoordinator { get; set; } = default!;
    [Inject] private IReportGraphLockService _reportGraphLockService { get; set; } = default!;
    [Inject] private IConfiguration _configuration { get; set; } = default!;
    #endregion

    #region Properties
    private RadzenDataGrid<HazardFile>? _filesGrid;
    private IEnumerable<HazardFile> _files = new List<HazardFile>();
    private List<HazardFile> _allFiles = new List<HazardFile>(); // Store all files for client-side filtering
    private readonly Dictionary<string, string> _uploadedByDisplayNameByCode = new(StringComparer.OrdinalIgnoreCase);
    private int _totalCount;
    private bool _isLoading = false;

    // File viewing properties
    private bool _showFileModal = false;
    private bool _isLoadingFile = false;
    private HazardFile? _selectedFile = null;
    private string _fileDataUrl = string.Empty;
    private string _fileTextContent = string.Empty;
    private string _fileViewError = string.Empty;

    // File metadata edit properties
    private bool _showEditModal = false;
    private bool _isSavingMetadata = false;
    private HazardFile? _editingFile;
    private string _editHazardCode = string.Empty;
    private string _editReportCode = string.Empty;
    private string _editDescription = string.Empty;
    private string _editCategory = string.Empty;
    private bool _editIsConfidential = false;

    // New file upload properties
    private bool _showAddModal = false;
    private bool _isSavingNewFile = false;
    private string _newHazardCode = string.Empty;
    private string _newReportCode = string.Empty;
    private string _newDescription = string.Empty;
    private string _newFileName = string.Empty;
    private string _newFileContentType = string.Empty;
    private byte[]? _newFileData;
    private long _newFileSizeBytes;
    private long _maxFileUploadSizeBytes => _configuration.GetMaxFileUploadSizeBytes();
    private int _maxFileUploadSizeForRadzen => _configuration.GetMaxFileUploadSizeForRadzen();
    private string _maxFileUploadSizeDisplay => FormatFileSize(_maxFileUploadSizeBytes);
    private string _acceptedFileExtensions => _configuration.GetAcceptedFileExtensions();
    private string _allowedFileTypesDisplay => _configuration.GetAllowedFileExtensionsDisplay();
    private readonly HashSet<string> _lockedRecordKeys = new(StringComparer.OrdinalIgnoreCase);
    private string _activeRecordLockKey = string.Empty;
    private string _activeReportCode = string.Empty;
    #endregion
    
    #region Lifecycle Methods
    protected override async Task OnInitializedAsync()
    {
        EventBusDispatcher.Register(this, _currentUserService?.UserCode ?? string.Empty, BuildCurrentSessionKey());
        HydrateLockedRecordKeys();
        await LoadInitialData();
    }

    private void HydrateLockedRecordKeys()
    {
        _lockedRecordKeys.Clear();
        foreach (var lockKey in RecordLockStateStore.GetLockedKeys())
        {
            _lockedRecordKeys.Add(lockKey);
        }
    }

    public void Dispose()
    {
        EventBusDispatcher.Unregister(this);
        _reportGraphLockService.StopHeartbeat(BuildCurrentSessionKey());
        _ = InvokeAsync(() => ReleaseActiveRecordLockAsync("NavigationAway"));
    }

    public async Task HandleEventAsync(NotificationSeverity severity, string title, string message, int duration)
    {
        if (!title.Contains(LiveUpdateEventNames.RecordEditLocked, StringComparison.OrdinalIgnoreCase)
            && !title.Contains(LiveUpdateEventNames.RecordEditReleased, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var lockKey = LiveUpdateRecordLockMessage.TryExtractLockKey(message);
        if (!LiveUpdateRecordLock.TryGetReportCode(lockKey, out _))
        {
            return;
        }

        await InvokeAsync(async () =>
        {
            if (title.Contains(LiveUpdateEventNames.RecordEditLocked, StringComparison.OrdinalIgnoreCase))
            {
                _lockedRecordKeys.Add(lockKey!);
            }
            else
            {
                _lockedRecordKeys.Remove(lockKey!);
                await LoadInitialData();
                if (_filesGrid is not null)
                {
                    await _filesGrid.Reload();
                }
            }

            StateHasChanged();
        });
    }

    private string BuildCurrentSessionKey()
    {
        return $"hazard-file-listing:{_currentUserService?.UserCode}:{GetHashCode()}";
    }

    private bool IsRecordLocked(string? reportCode)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
        {
            return false;
        }

        var lockKey = LiveUpdateRecordLock.BuildKey(reportCode);
        var isStoreLocked = RecordLockStateStore.IsLockKeyLocked(lockKey);
        if (!isStoreLocked)
        {
            _lockedRecordKeys.Remove(lockKey);
        }

        return _lockedRecordKeys.Contains(lockKey) || isStoreLocked;
    }

    private async Task<bool> TryAcquireRecordLockAsync(string? reportCode, string action)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
        {
            await _notificationHelper.ShowWarningAsync("Unable to lock record graph because report code is missing.");
            return false;
        }

        var lockKey = LiveUpdateRecordLock.BuildKey(reportCode);
        var isStoreLocked = RecordLockStateStore.IsLockKeyLocked(lockKey);
        if (_lockedRecordKeys.Contains(lockKey) || isStoreLocked)
        {
            await _notificationHelper.ShowWarningAsync($"Report {reportCode} and related records are locked by another session.");
            return false;
        }

        _activeRecordLockKey = lockKey;
        _activeReportCode = reportCode;
        _lockedRecordKeys.Add(lockKey);
        await _reportGraphLockService.TryAcquireAsync(
            reportCode,
            BuildCurrentSessionKey(),
            _currentUserService?.UserCode,
            nameof(HazardFileListing),
            nameof(HazardFile),
            action);
        return true;
    }

    private async Task ReleaseActiveRecordLockAsync(string action)
    {
        var lockKey = _activeRecordLockKey;
        if (string.IsNullOrWhiteSpace(lockKey) && !string.IsNullOrWhiteSpace(_activeReportCode))
        {
            lockKey = LiveUpdateRecordLock.BuildKey(_activeReportCode);
        }

        if (string.IsNullOrWhiteSpace(lockKey))
        {
            return;
        }

        _activeRecordLockKey = string.Empty;
        _activeReportCode = string.Empty;
        _lockedRecordKeys.Remove(lockKey);
        await _reportGraphLockService.ReleaseAsync(
            LiveUpdateRecordLock.TryGetReportCode(lockKey, out var reportCode) ? reportCode : _activeReportCode,
            BuildCurrentSessionKey(),
            _currentUserService?.UserCode,
            nameof(HazardFileListing),
            nameof(HazardFile),
            action);
    }

    private async Task PublishRecordLockAsync(string lockKey, bool isLocked, string action)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = nameof(HazardFileListing),
            OccurredOn = DateTime.Now,
            ActorUserCode = _currentUserService?.UserCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action, _currentUserService?.UserCode),
            EntityType = nameof(HazardFile),
            EntityCode = lockKey
        });
    }

    private async Task EditFile(HazardFile file)
    {
        if (!await TryAcquireRecordLockAsync(file.ReportCode, "EditOpen"))
        {
            return;
        }

        _showFileModal = false;
        _selectedFile = null;
        _fileDataUrl = string.Empty;
        _fileTextContent = string.Empty;
        _fileViewError = string.Empty;

        _editingFile = file;
        _editHazardCode = file.HazardCode ?? string.Empty;
        _editReportCode = file.ReportCode ?? string.Empty;
        _editDescription = file.Description ?? string.Empty;
        _editCategory = file.Category ?? string.Empty;
        _editIsConfidential = file.IsConfidential;
        _showEditModal = true;
    }

    private async Task CloseEditModal()
    {
        await ReleaseActiveRecordLockAsync("EditClosed");
        _showEditModal = false;
        _editingFile = null;
        _editHazardCode = string.Empty;
        _editReportCode = string.Empty;
        _editDescription = string.Empty;
        _editCategory = string.Empty;
        _editIsConfidential = false;
    }

    private async Task SaveFileMetadata()
    {
        if (_editingFile is null)
        {
            return;
        }

        try
        {
            _isSavingMetadata = true;
            StateHasChanged();

            var getFileResult = await _mediator.SendAsync(new GetHazardFileByCodeQuery(_editingFile.Code), CancellationToken.None);
            if (getFileResult.IsFailure || getFileResult.Value is null)
            {
                await ShowErrorAsyncNotification("Unable to load hazard file for update.");
                return;
            }

            var fileToUpdate = getFileResult.Value;
            fileToUpdate.HazardCode = _editHazardCode.Trim();
            fileToUpdate.ReportCode = string.IsNullOrWhiteSpace(_editReportCode) ? null : _editReportCode.Trim();
            fileToUpdate.Description = string.IsNullOrWhiteSpace(_editDescription) ? null : _editDescription.Trim();
            fileToUpdate.Category = string.IsNullOrWhiteSpace(_editCategory) ? null : _editCategory.Trim();
            fileToUpdate.IsConfidential = _editIsConfidential;
            fileToUpdate.UpdatedDate = DateTime.Now;

            var updateResult = await _mediator.SendAsync(new UpdateHazardFileCommand(fileToUpdate), CancellationToken.None);
            if (updateResult.IsFailure || updateResult.Value is null)
            {
                await ShowErrorAsyncNotification(updateResult.Error?.Message ?? "Failed to update hazard file metadata.");
                return;
            }

            await ShowSuccessAsyncNotification("Hazard file metadata updated successfully.");
            await CloseEditModal();
            await LoadInitialData();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating hazard file metadata for file {Code}", _editingFile.Code);
            await ShowErrorAsyncNotification("An error occurred while updating hazard file metadata.");
        }
        finally
        {
            _isSavingMetadata = false;
            StateHasChanged();
        }
    }

    private void OpenAddModal()
    {
        _ = OpenAddUploadDialogAsync();
    }

    private async Task OpenAddUploadDialogAsync()
    {
        var options = new DialogOptions
        {
            Width = "1098px",
            Height = "584px",
            Resizable = true,
            Draggable = true,
            CloseDialogOnOverlayClick = false,
            CloseDialogOnEsc = true
        };

        var parameters = new Dictionary<string, object?>
        {
            { "HazardCode", string.Empty },
            { "ReportCode", string.Empty },
            { "InvestigationCode", string.Empty }
        };

        var result = await _dialogService.OpenAsync<SMS3.Components.Pages.SMSRiskManagement.Components.UploadFileDialog>(
            "Upload File",
            parameters,
            options);

        if (result == true)
        {
            await ShowSuccessAsyncNotification("Hazard file uploaded successfully.");
            await LoadInitialData();
        }
    }

    private void CloseAddModal()
    {
        _showAddModal = false;
        _isSavingNewFile = false;
        _newHazardCode = string.Empty;
        _newReportCode = string.Empty;
        _newDescription = string.Empty;
        _newFileName = string.Empty;
        _newFileContentType = string.Empty;
        _newFileData = null;
        _newFileSizeBytes = 0;
    }

    private async Task OnNewFileInputChange(UploadChangeEventArgs args)
    {
        var selectedFile = args.Files?.FirstOrDefault();
        if (selectedFile is null)
        {
            return;
        }

        try
        {
            if (!_configuration.IsFileExtensionAllowed(selectedFile.Name))
            {
                await ShowErrorAsyncNotification($"File type for '{selectedFile.Name}' is not allowed by configuration policy.");
                return;
            }

            if (selectedFile.Size > _maxFileUploadSizeBytes)
            {
                await ShowErrorAsyncNotification($"File '{selectedFile.Name}' exceeds the {_maxFileUploadSizeDisplay} limit.");
                return;
            }

            byte[] fileData;
            await using (var stream = selectedFile.OpenReadStream(maxAllowedSize: _maxFileUploadSizeBytes))
            await using (var memoryStream = new MemoryStream())
            {
                await stream.CopyToAsync(memoryStream);
                fileData = memoryStream.ToArray();
            }

            _newFileName = selectedFile.Name;
            _newFileContentType = selectedFile.ContentType ?? "application/octet-stream";
            _newFileData = fileData;
            _newFileSizeBytes = selectedFile.Size;

            await ShowInfoAsyncNotification($"Selected file '{_newFileName}'. Upload to continue.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error selecting new hazard file");
            await ShowErrorAsyncNotification("Failed to read selected file.");
        }
    }

    private async Task SaveNewFile()
    {
        if (string.IsNullOrWhiteSpace(_newHazardCode))
        {
            await ShowErrorAsyncNotification("Hazard ID is required.");
            return;
        }

        if (_newFileData is null || _newFileData.Length == 0 || string.IsNullOrWhiteSpace(_newFileName))
        {
            await ShowErrorAsyncNotification("Please choose a file to upload.");
            return;
        }

        if (string.IsNullOrWhiteSpace(_newDescription))
        {
            await ShowErrorAsyncNotification("Description is required.");
            return;
        }

        try
        {
            _isSavingNewFile = true;
            StateHasChanged();

            var currentUserCode = string.IsNullOrWhiteSpace(_currentUserService.UserCode)
                ? "UNKNOWN"
                : _currentUserService.UserCode;

            var hazardFile = new HazardFile(new HazardFileID("HF-0000"))
            {
                Code = "HF-0000",
                HazardCode = _newHazardCode.Trim(),
                ReportCode = string.IsNullOrWhiteSpace(_newReportCode) ? null : _newReportCode.Trim(),
                FileName = _newFileName.Trim(),
                FileType = GetFileTypeFromName(_newFileName),
                ContentType = _newFileContentType,
                FileSizeBytes = _newFileSizeBytes,
                FileData = _newFileData,
                Description = _newDescription.Trim(),
                UploadedBy = currentUserCode,
                UploadedDate = DateTime.Now,
                CreatedBy = currentUserCode,
                CreatedDate = DateTime.Now,
                IsActive = true
            };

            var createResult = await _mediator.SendAsync(new CreateHazardFileCommand(hazardFile), CancellationToken.None);
            if (createResult.IsFailure || createResult.Value is null)
            {
                await ShowErrorAsyncNotification(createResult.Error?.Message ?? "Failed to upload hazard file.");
                return;
            }

            await ShowSuccessAsyncNotification("Hazard file uploaded successfully.");
            CloseAddModal();
            await LoadInitialData();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error uploading hazard file");
            await ShowErrorAsyncNotification("An error occurred while uploading the hazard file.");
        }
        finally
        {
            _isSavingNewFile = false;
            StateHasChanged();
        }
    }
    #endregion

    #region Data Loading Methods
    private async Task LoadInitialData()
    {
        try
        {
            _isLoading = true;
            StateHasChanged();

            _logger.LogInformation("Loading hazard files for listing view");

            var query = new GetActiveHazardFilesQuery();
            var result = await _mediator.SendAsync(query, CancellationToken.None);

            if (result.IsSuccess && result.Value is not null)
            {
                _allFiles = result.Value.ToList(); // Store all files for filtering/sorting
                await PopulateUploadedByDisplayNamesAsync(_allFiles);
                _files = _allFiles.Take(15).ToList(); // Initially show first page
                _totalCount = _allFiles.Count();
                _logger.LogInformation("Loaded {Count} hazard files for listing", _totalCount);

                // Show success notification if we have data
                if (_totalCount > 0)
                {
                    await ShowSuccessAsyncNotification($"{_totalCount} hazard files");
                }
                else
                {
                    await ShowInfoAsyncNotification("No hazard files found");
                }
            }
            else
            {
                // Initialize with empty lists to prevent null reference issues
                _allFiles = new List<HazardFile>();
                _files = _allFiles;
                _totalCount = 0;
                
                await ShowErrorAsyncNotification("Failed to load hazard files");
                _logger.LogError("Failed to load hazard files: {Error}", result.Error?.Message);
            }
        }
        catch (Exception ex)
        {
            // Ensure we always have valid collections even if an error occurs
            _allFiles = new List<HazardFile>();
            _files = _allFiles;
            _totalCount = 0;
            _uploadedByDisplayNameByCode.Clear();

            _logger.LogError(ex, "Error loading hazard files");
            await ShowErrorAsyncNotification($"Error loading hazard files: {ex.Message}");
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }

    private async Task LoadData(LoadDataArgs args)
    {
        try
        {
            _isLoading = true;
            StateHasChanged();

            _logger.LogInformation("LoadData called with Skip: {Skip}, Top: {Top}, OrderBy: {OrderBy}, Filters: {FiltersCount}", 
                args.Skip, args.Top, args.OrderBy, args.Filters?.Count() ?? 0);

            // If we don't have all files yet, load them first
            if (_allFiles is null || !_allFiles.Any())
            {
                _logger.LogInformation("No files cached, loading initial data");
                await LoadInitialData();
                return;
            }

            // Start with all files
            var query = _allFiles.AsQueryable();
            _logger.LogInformation("Starting with {Count} total files", query.Count());

            // Apply filtering
            if (args.Filters is not null && args.Filters.Any())
            {
                query = ApplyFiltering(query, args);
                _logger.LogInformation("After filtering: {Count} files", query.Count());
            }

            // Get total count after filtering but before paging
            _totalCount = query.Count();

            // Apply sorting
            if (!string.IsNullOrEmpty(args.OrderBy))
            {
                _logger.LogInformation("Applying sorting: {OrderBy}", args.OrderBy);
                query = ApplySorting(query, args.OrderBy);
                _logger.LogInformation("Sorting applied successfully");
            }
            else
            {
                // Default sorting by UploadedDate descending
                _logger.LogInformation("Applying default sort by UploadedDate");
                query = query.OrderByDescending(f => f.UploadedDate ?? DateTime.MinValue);
            }

            // Apply paging
            if (args.Skip.HasValue && args.Skip > 0)
            {
                _logger.LogInformation("Applying skip: {Skip}", args.Skip);
                query = query.Skip(args.Skip.Value);
            }

            const int pageSize = 15;
            _logger.LogInformation("Applying take: {Top}", pageSize);
            query = query.Take(pageSize);

            _files = query.ToList();

            _logger.LogInformation("Applied filtering/sorting/paging. Showing {Count} of {Total} files", 
                _files.Count(), _totalCount);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in LoadData with args: Skip={Skip}, Top={Top}, OrderBy={OrderBy}, Filters={FiltersCount}", 
                args.Skip, args.Top, args.OrderBy, args.Filters?.Count() ?? 0);
            await ShowErrorAsyncNotification($"Error loading data: {ex.Message}");
            
            // Fallback to show all data without filtering/sorting
            try
            {
                _files = _allFiles ?? new List<HazardFile>();
                _totalCount = _files.Count();
            }
            catch (Exception fallbackEx)
            {
                _logger.LogError(fallbackEx, "Error in LoadData fallback");
                _files = new List<HazardFile>();
                _totalCount = 0;
            }
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }

    /// <summary>
    /// Apply filtering based on Radzen DataGrid filter arguments
    /// </summary>
    private IQueryable<HazardFile> ApplyFiltering(IQueryable<HazardFile> query, LoadDataArgs args)
    {
        try
        {
            _logger.LogInformation("ApplyFiltering called with Filters count: {FilterCount}", args.Filters?.Count() ?? 0);

            // Handle advanced column-specific filters
            if (args.Filters is not null && args.Filters.Any())
            {
                _logger.LogInformation("Applying {Count} advanced filters", args.Filters.Count());
                
                foreach (var filter in args.Filters)
                {
                    var columnName = filter.Property?.ToLower();
                    var filterValue = filter.FilterValue?.ToString()?.ToLower();
                    var filterOperator = filter.FilterOperator;

                    _logger.LogInformation("Processing filter - Column: {Column}, Value: {Value}, Operator: {Operator}", 
                        columnName, filterValue, filterOperator);

                    if (string.IsNullOrEmpty(filterValue)) continue;

                    switch (columnName)
                    {
                        case "code":
                            query = ApplyStringFilter(query, f => f.Code, filterValue, filterOperator);
                            break;
                        case "hazardcode":
                            query = ApplyStringFilter(query, f => f.HazardCode, filterValue, filterOperator);
                            break;
                        case "reportcode":
                            query = ApplyStringFilter(query, f => f.ReportCode, filterValue, filterOperator);
                            break;
                        case "filename":
                            query = ApplyStringFilter(query, f => f.FileName, filterValue, filterOperator);
                            break;
                        case "filetype":
                            query = ApplyStringFilter(query, f => f.FileType, filterValue, filterOperator);
                            break;
                        case "description":
                            query = ApplyStringFilter(query, f => f.Description, filterValue, filterOperator);
                            break;
                        case "uploadedby":
                            query = ApplyStringFilter(query, f => f.UploadedBy, filterValue, filterOperator);
                            break;
                        case "category":
                            query = ApplyStringFilter(query, f => f.Category, filterValue, filterOperator);
                            break;
                        case "filesizebytes":
                            if (long.TryParse(filter.FilterValue?.ToString(), out var sizeValue))
                            {
                                query = ApplyNumericFilter(query, f => f.FileSizeBytes, sizeValue, filterOperator);
                            }
                            break;
                        case "uploadeddate":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var uploadedDateValue))
                            {
                                query = ApplyDateFilter(query, f => f.UploadedDate, uploadedDateValue, filterOperator);
                            }
                            break;
                        case "createddate":
                            if (DateTime.TryParse(filter.FilterValue?.ToString(), out var createdDateValue))
                            {
                                query = ApplyDateFilter(query, f => f.CreatedDate, createdDateValue, filterOperator);
                            }
                            break;
                        default:
                            _logger.LogWarning("Unknown filter column: {ColumnName}", columnName);
                            break;
                    }
                }
            }

            return query;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying filters - Filters: {@Filters}", 
                args.Filters?.Select(f => new { f.Property, f.FilterValue, f.FilterOperator }));
            return query; // Return unfiltered query if filtering fails
        }
    }

    /// <summary>
    /// Apply string-based filtering with different operators
    /// </summary>
    private IQueryable<HazardFile> ApplyStringFilter(IQueryable<HazardFile> query, Expression<Func<HazardFile, string?>> propertySelector, string filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Contains => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().Contains(filterValue))),
            FilterOperator.StartsWith => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().StartsWith(filterValue))),
            FilterOperator.EndsWith => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().EndsWith(filterValue))),
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower() == filterValue)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => string.IsNullOrEmpty(value) || value.ToLower() != filterValue)),
            _ => query.Where(CombineExpressions(propertySelector, value => !string.IsNullOrEmpty(value) && value.ToLower().Contains(filterValue)))
        };
    }

    private static string GetFileTypeFromName(string fileName)
    {
        var extension = Path.GetExtension(fileName)?.TrimStart('.').ToLowerInvariant();
        return string.IsNullOrWhiteSpace(extension) ? "other" : extension;
    }

    /// <summary>
    /// Apply numeric filtering (for FileSizeBytes, etc.)
    /// </summary>
    private IQueryable<HazardFile> ApplyNumericFilter(IQueryable<HazardFile> query, Expression<Func<HazardFile, long>> propertySelector, long filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => value == filterValue)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => value != filterValue)),
            FilterOperator.LessThan => query.Where(CombineExpressions(propertySelector, value => value < filterValue)),
            FilterOperator.LessThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value <= filterValue)),
            FilterOperator.GreaterThan => query.Where(CombineExpressions(propertySelector, value => value > filterValue)),
            FilterOperator.GreaterThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value >= filterValue)),
            _ => query.Where(CombineExpressions(propertySelector, value => value == filterValue))
        };
    }

    /// <summary>
    /// Apply date-based filtering with different operators
    /// </summary>
    private IQueryable<HazardFile> ApplyDateFilter(IQueryable<HazardFile> query, Expression<Func<HazardFile, DateTime?>> propertySelector, DateTime filterValue, FilterOperator filterOperator)
    {
        return filterOperator switch
        {
            FilterOperator.Equals => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date == filterValue.Date)),
            FilterOperator.NotEquals => query.Where(CombineExpressions(propertySelector, value => !value.HasValue || value.Value.Date != filterValue.Date)),
            FilterOperator.LessThan => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date < filterValue.Date)),
            FilterOperator.LessThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date <= filterValue.Date)),
            FilterOperator.GreaterThan => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date > filterValue.Date)),
            FilterOperator.GreaterThanOrEquals => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date >= filterValue.Date)),
            _ => query.Where(CombineExpressions(propertySelector, value => value.HasValue && value.Value.Date == filterValue.Date))
        };
    }

    /// <summary>
    /// Combine property selector with condition expression
    /// </summary>
    private Expression<Func<HazardFile, bool>> CombineExpressions<T>(Expression<Func<HazardFile, T>> propertySelector, Expression<Func<T, bool>> condition)
    {
        var parameter = propertySelector.Parameters[0];
        var property = propertySelector.Body;
        var conditionBody = condition.Body;
        var conditionParameter = condition.Parameters[0];

        // Replace the condition parameter with the property expression
        var visitor = new ParameterReplacementVisitor(conditionParameter, property);
        var newConditionBody = visitor.Visit(conditionBody);

        return Expression.Lambda<Func<HazardFile, bool>>(newConditionBody, parameter);
    }

    /// <summary>
    /// Apply sorting based on OrderBy parameter from Radzen DataGrid
    /// </summary>
    private IQueryable<HazardFile> ApplySorting(IQueryable<HazardFile> query, string orderBy)
    {
        try
        {
            if (string.IsNullOrEmpty(orderBy)) return query;

            var parts = orderBy.Split(' ');
            var propertyName = parts[0].ToLower();
            var isDescending = parts.Length > 1 && parts[1].ToLower() == "desc";

            _logger.LogInformation("Applying sorting: Property={PropertyName}, Descending={IsDescending}", propertyName, isDescending);

            return propertyName switch
            {
                "code" => isDescending ? query.OrderByDescending(f => f.Code ?? "") : query.OrderBy(f => f.Code ?? ""),
                "hazardcode" => isDescending ? query.OrderByDescending(f => f.HazardCode ?? "") : query.OrderBy(f => f.HazardCode ?? ""),
                "reportcode" => isDescending ? query.OrderByDescending(f => f.ReportCode ?? "") : query.OrderBy(f => f.ReportCode ?? ""),
                "filename" => isDescending ? query.OrderByDescending(f => f.FileName ?? "") : query.OrderBy(f => f.FileName ?? ""),
                "filetype" => isDescending ? query.OrderByDescending(f => f.FileType ?? "") : query.OrderBy(f => f.FileType ?? ""),
                "description" => isDescending ? query.OrderByDescending(f => f.Description ?? "") : query.OrderBy(f => f.Description ?? ""),
                "uploadedby" => isDescending ? query.OrderByDescending(f => f.UploadedBy ?? "") : query.OrderBy(f => f.UploadedBy ?? ""),
                "category" => isDescending ? query.OrderByDescending(f => f.Category ?? "") : query.OrderBy(f => f.Category ?? ""),
                "filesizebytes" => isDescending ? query.OrderByDescending(f => f.FileSizeBytes) : query.OrderBy(f => f.FileSizeBytes),
                "uploadeddate" => isDescending ? query.OrderByDescending(f => f.UploadedDate) : query.OrderBy(f => f.UploadedDate),
                "createddate" => isDescending ? query.OrderByDescending(f => f.CreatedDate) : query.OrderBy(f => f.CreatedDate),
                "updateddate" => isDescending ? query.OrderByDescending(f => f.UpdatedDate) : query.OrderBy(f => f.UpdatedDate),
                _ => query.OrderByDescending(f => f.UploadedDate ?? DateTime.MinValue) // Default sort with null handling
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying sorting for OrderBy: {OrderBy}", orderBy);
            return query.OrderByDescending(f => f.UploadedDate ?? DateTime.MinValue); // Fallback to default sort
        }
    }
    #endregion

    #region Helper Methods - Keep existing functionality but improved
    private static Expression<Func<HazardFile, object>> GetPropertyExpression(string propertyName)
    {
        var parameter = Expression.Parameter(typeof(HazardFile), "x");
        var property = Expression.Property(parameter, propertyName);
        var conversion = Expression.Convert(property, typeof(object));
        return Expression.Lambda<Func<HazardFile, object>>(conversion, parameter);
    }

    private string FormatFileSize(long bytes)
    {
        const int scale = 1024;
        string[] orders = { "GB", "MB", "KB", "Bytes" };
        long max = (long)Math.Pow(scale, orders.Length - 1);

        foreach (string order in orders)
        {
            if (bytes > max)
                return $"{decimal.Divide(bytes, max):##.##} {order}";
            max /= scale;
        }
        return "0 Bytes";
    }

    private static bool ShouldUseStoredExternalPath(HazardFile file)
    {
        if (string.IsNullOrWhiteSpace(file.FilePath))
        {
            return false;
        }

        var storageType = file.StorageType ?? string.Empty;
        if (storageType.Equals("Cloud", StringComparison.OrdinalIgnoreCase) ||
            storageType.Equals("FileSystem", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Uri.TryCreate(file.FilePath, UriKind.Absolute, out _);
    }

    private static string ResolveExternalFilePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return string.Empty;
        }

        if (Uri.TryCreate(filePath, UriKind.Absolute, out _))
        {
            return filePath;
        }

        if (filePath.StartsWith("//", StringComparison.Ordinal))
        {
            return $"https:{filePath}";
        }

        if (!filePath.Contains('/') && !filePath.Contains('\\'))
        {
            return filePath;
        }

        return filePath.TrimStart('~');
    }

    private string ResolveUploadedByDisplayName(string? uploadedBy)
    {
        if (string.IsNullOrWhiteSpace(uploadedBy))
        {
            return string.Empty;
        }

        var uploadedByCode = uploadedBy.Trim();
        if (string.Equals(uploadedByCode, SystemConstants.FlyPdxApiSource, StringComparison.OrdinalIgnoreCase))
        {
            return SystemConstants.FlyPdxApiSource;
        }

        return _uploadedByDisplayNameByCode.TryGetValue(uploadedByCode, out var displayName)
            && !string.IsNullOrWhiteSpace(displayName)
                ? displayName
                : uploadedByCode;
    }

    private async Task PopulateUploadedByDisplayNamesAsync(IEnumerable<HazardFile> files)
    {
        _uploadedByDisplayNameByCode.Clear();

        var uploadedByCodes = files
            .Select(file => file.UploadedBy?.Trim())
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Where(code => !string.Equals(code, SystemConstants.FlyPdxApiSource, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!uploadedByCodes.Any())
        {
            return;
        }

        var applicationUsersResult = await _mediator.SendAsync(new GetAllSMSApplicationUsersQuery(), CancellationToken.None);
        if (applicationUsersResult.IsSuccess && applicationUsersResult.Value is not null)
        {
            foreach (var user in applicationUsersResult.Value.Where(user => !string.IsNullOrWhiteSpace(user.Code)))
            {
                _uploadedByDisplayNameByCode[user.Code.Trim()] = user.DisplayName;
            }
        }

        var organizationalUsersResult = await _mediator.SendAsync(new GetAllSMSOrganizationalUsersQuery(), CancellationToken.None);
        if (organizationalUsersResult.IsSuccess && organizationalUsersResult.Value is not null)
        {
            foreach (var user in organizationalUsersResult.Value.Where(user => !string.IsNullOrWhiteSpace(user.Code)))
            {
                _uploadedByDisplayNameByCode[user.Code.Trim()] = user.DisplayName;
            }
        }

        var stakeholderUsersResult = await _mediator.SendAsync(new GetAllSMSStakeholderUsersQuery(), CancellationToken.None);
        if (stakeholderUsersResult.IsSuccess && stakeholderUsersResult.Value is not null)
        {
            foreach (var user in stakeholderUsersResult.Value.Where(user => !string.IsNullOrWhiteSpace(user.Code)))
            {
                _uploadedByDisplayNameByCode[user.Code.Trim()] = user.DisplayName;
            }
        }

        foreach (var code in uploadedByCodes)
        {
            if (code is not null && !_uploadedByDisplayNameByCode.ContainsKey(code))
            {
                _uploadedByDisplayNameByCode[code] = code;
            }
        }
    }

    public static bool IsImageFile(string? fileType) =>
        !string.IsNullOrEmpty(fileType) && (fileType.ToLower() is "jpg" or "jpeg" or "png" or "gif" or "bmp" or "webp");

    public static bool IsPdfFile(string? fileType) =>
        !string.IsNullOrEmpty(fileType) && fileType.ToLower() == "pdf";

    public static bool IsTextFile(string? fileType) =>
        !string.IsNullOrEmpty(fileType) && (fileType.ToLower() is "txt" or "csv" or "log" or "xml" or "json");

    public static bool IsVideoFile(string? fileType) =>
        !string.IsNullOrEmpty(fileType) && (fileType.ToLower() is "mp4" or "avi" or "mov" or "wmv" or "webm");

    public static string GetMimeType(string? fileType)
    {
        if (string.IsNullOrEmpty(fileType)) return "application/octet-stream";

        return fileType.ToLower() switch
        {
            "jpg" or "jpeg" => "image/jpeg",
            "png" => "image/png",
            "gif" => "image/gif",
            "bmp" => "image/bmp",
            "webp" => "image/webp",
            "pdf" => "application/pdf",
            "txt" => "text/plain",
            "csv" => "text/csv",
            "xml" => "text/xml",
            "json" => "application/json",
            "mp4" => "video/mp4",
            "avi" => "video/avi",
            "mov" => "video/quicktime",
            "wmv" => "video/x-ms-wmv",
            "webm" => "video/webm",
            "doc" => "application/msword",
            "docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => "application/octet-stream"
        };
    }

    private int ExtractIdFromCode(string code)
    {
        // This is a placeholder implementation
        // You'll need to implement this based on your ID extraction strategy
        // For now, return 1 as a test - the actual implementation will depend on your code format
        return 1;
    }

    /// <summary>
    /// Shows error notification to user via EventBus
    /// </summary>
    private async Task ShowErrorAsyncNotification(string message)
    {
        await _notificationHelper.ShowErrorAsync(message, 7000);
    }

    /// <summary>
    /// Shows success notification to user via EventBus
    /// </summary>
    private async Task ShowSuccessAsyncNotification(string message)
    {
        await _notificationHelper.ShowSuccessAsync(message, 5000);
    }

    /// <summary>
    /// Shows info notification to user via EventBus
    /// </summary>
    private async Task ShowInfoAsyncNotification(string message)
    {
        await _notificationHelper.ShowInfoAsync(message, 5000);
    }
    #endregion

    #region File Action Methods - Enhanced with better error handling
    // ===============================
    // READ FILE FUNCTIONALITY
    // ===============================
    private async Task ReadFile(HazardFile file)
    {
        try
        {
            if (!await TryAcquireRecordLockAsync(file.ReportCode, "ViewOpen"))
            {
                return;
            }

            _logger.LogInformation("Reading file: {Code} - {FileName}", file.Code, file.FileName);

            if (ShouldUseStoredExternalPath(file))
            {
                var resolvedPath = ResolveExternalFilePath(file.FilePath);
                await _jsRuntime.InvokeVoidAsync("open", resolvedPath, "_blank");
                await ShowInfoAsyncNotification($"Opened '{file.FileName}' in a new tab.");
                await ReleaseActiveRecordLockAsync("ViewExternalOpened");
                return;
            }

            _showEditModal = false;
            _editingFile = null;

            _selectedFile = file;
            _showFileModal = true;
            _isLoadingFile = true;
            _fileViewError = string.Empty;
            _fileDataUrl = string.Empty;
            _fileTextContent = string.Empty;
            StateHasChanged();

            // Get file data using correct CQRS query
            var query = new GetHazardFileDataQuery(file.Code);
            var result = await _mediator.SendAsync(query, CancellationToken.None);

            if (result.IsFailure || result.Value?.FileData is null)
            {
                _fileViewError = "Could not load file data. File may be stored externally or corrupted.";
                _logger.LogWarning("Failed to load file data for: {Code}", file.Code);
                return;
            }

            var fileWithData = result.Value;

            // Process based on file type
            if (IsImageFile(file.FileType))
            {
                _fileDataUrl = CreateDataUrl(fileWithData.FileData, GetMimeType(file.FileType));
            }
            else if (IsPdfFile(file.FileType))
            {
                _fileDataUrl = CreateDataUrl(fileWithData.FileData, "application/pdf");
            }
            else if (IsTextFile(file.FileType))
            {
                _fileTextContent = Encoding.UTF8.GetString(fileWithData.FileData);
            }
            else if (IsVideoFile(file.FileType))
            {
                _fileDataUrl = CreateDataUrl(fileWithData.FileData, GetMimeType(file.FileType));
            }
            else
            {
                _fileViewError = $"Preview not supported for {file.FileType} files. You can download the file instead.";
            }

            _logger.LogInformation("Successfully loaded file data for viewing: {Code}", file.Code);
            await ShowInfoAsyncNotification($"Opened file viewer for {file.FileName}");
        }
        catch (Exception ex)
        {
            await ReleaseActiveRecordLockAsync("ViewFailed");
            _logger.LogError(ex, "Error reading file: {Code}", file.Code);
            _fileViewError = "An error occurred while loading the file.";
            await ShowErrorAsyncNotification("Error reading file");
        }
        finally
        {
            _isLoadingFile = false;
            StateHasChanged();
        }
    }

    // ===============================
    // DELETE FILE FUNCTIONALITY  
    // ===============================
    private async Task DeleteFile(HazardFile file)
    {
        var lockAcquired = false;
        try
        {
            if (!await TryAcquireRecordLockAsync(file.ReportCode, "DeleteStart"))
            {
                return;
            }

            lockAcquired = true;

            var confirmed = await _dialogService.Confirm(
                $"Are you sure you want to delete '{file.FileName}'?\n\nThis action cannot be undone.",
                "Delete File",
                new ConfirmOptions()
                {
                    OkButtonText = "Yes, Delete",
                    CancelButtonText = "Cancel"
                });

            if (confirmed == true)
            {
                _logger.LogInformation("Deleting file: {Code} - {FileName}", file.Code, file.FileName);

                // Use correct CQRS command for deactivation (soft delete)
                var command = new DeactivateHazardFileCommand(
                    file.Code,
                    "Deleted by user from HazardFileListing"
                );

                var result = await _mediator.SendAsync(command, CancellationToken.None);

                if (result.IsSuccess)
                {
                    await ShowSuccessAsyncNotification($"File '{file.FileName}' has been deleted successfully.");

                    // Reload the data to reflect changes
                    await LoadInitialData();
                    StateHasChanged();

                    _logger.LogInformation("Successfully deleted file: {Code}", file.Code);
                }
                else
                {
                    await ShowErrorAsyncNotification($"Failed to delete file: {result.Error?.Message}");
                    _logger.LogError("Failed to delete file {Code}: {Error}", file.Code, result.Error?.Message);
                }
            }
            else
            {
                if (lockAcquired)
                {
                    await ReleaseActiveRecordLockAsync("DeleteCancelled");
                    lockAcquired = false;
                }
            }
        }
        catch (Exception ex)
        {
            if (lockAcquired)
            {
                await ReleaseActiveRecordLockAsync("DeleteFailed");
                lockAcquired = false;
            }
            _logger.LogError(ex, "Error deleting file: {Code}", file.Code);
            await ShowErrorAsyncNotification("An error occurred while deleting the file.");
        }
        finally
        {
            if (lockAcquired)
            {
                await ReleaseActiveRecordLockAsync("DeleteCompleted");
            }
        }
    }

    // ===============================
    // FILE MODAL METHODS
    // ===============================
    private async Task CloseFileModal()
    {
        await ReleaseActiveRecordLockAsync("ViewClosed");
        _showFileModal = false;
        _selectedFile = null;
        _fileDataUrl = string.Empty;
        _fileTextContent = string.Empty;
        _fileViewError = string.Empty;
        StateHasChanged();
    }

    private async Task DownloadFile()
    {
        if (_selectedFile is null) return;

        try
        {
            _logger.LogInformation("Downloading file: {Code} - {FileName}", _selectedFile.Code, _selectedFile.FileName);

            // Get file data if we don't have it
            if (string.IsNullOrEmpty(_fileDataUrl) && string.IsNullOrEmpty(_fileTextContent))
            {
                var query = new GetHazardFileDataQuery(_selectedFile.Code);
                var result = await _mediator.SendAsync(query, CancellationToken.None);

                if (result.IsFailure || result.Value?.FileData is null)
                {
                    await ShowErrorAsyncNotification("Could not download file - file data not available.");
                    return;
                }

                var fileData = Convert.ToBase64String(result.Value.FileData);
                await _jsRuntime.InvokeVoidAsync("downloadFileFromBase64", _selectedFile.FileName, fileData, GetMimeType(_selectedFile.FileType));
            }
            else if (!string.IsNullOrEmpty(_fileDataUrl))
            {
                // Extract base64 from data URL
                var base64Data = _fileDataUrl.Split(',')[1];
                await _jsRuntime.InvokeVoidAsync("downloadFileFromBase64", _selectedFile.FileName, base64Data, GetMimeType(_selectedFile.FileType));
            }
            else if (!string.IsNullOrEmpty(_fileTextContent))
            {
                var textBytes = Encoding.UTF8.GetBytes(_fileTextContent);
                var base64Data = Convert.ToBase64String(textBytes);
                await _jsRuntime.InvokeVoidAsync("downloadFileFromBase64", _selectedFile.FileName, base64Data, "text/plain");
            }

            await ShowSuccessAsyncNotification($"Downloaded '{_selectedFile.FileName}' successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error downloading file: {Code}", _selectedFile.Code);
            await ShowErrorAsyncNotification("An error occurred while downloading the file.");
        }
    }

    private string CreateDataUrl(byte[] data, string mimeType)
    {
        var base64 = Convert.ToBase64String(data);
        return $"data:{mimeType};base64,{base64}";
    }
    #endregion
}

