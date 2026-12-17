using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Configuration;
using Radzen;
using Radzen.Blazor;
using SMS3.Components.Pages.SMSRiskManagement.Models;
using SMS3.Configuration.Extensions;
namespace SMS3.Components.Pages.SMSRiskManagement.Components;

public partial class UploadFileSection
{
    [Inject] private IConfiguration _configuration { get; set; } = default!;

    [Parameter] public List<AttachedFile> AttachedFiles { get; set; } = new();
    [Parameter] public bool HasMissingFileDescriptions { get; set; }
    [Parameter] public string MissingDescriptionMessage { get; set; } = "Each attached file requires a description.";
    [Parameter] public string? AcceptedFileExtensions { get; set; }
    [Parameter] public string? AllowedFileTypesDisplay { get; set; }
    [Parameter] public int? MaxFileSize { get; set; }
    [Parameter] public string? MaxFileSizeDisplay { get; set; }
    [Parameter] public EventCallback<UploadChangeEventArgs> OnInputFileChange { get; set; }
    [Parameter] public EventCallback<int> OnViewFile { get; set; }
    [Parameter] public EventCallback<int> OnRemoveFile { get; set; }
    [Parameter] public EventCallback OnClearAllFiles { get; set; }
    [Parameter] public EventCallback OnFilesChanged { get; set; }

    private int _effectiveMaxFileSize => MaxFileSize ?? _configuration.GetMaxFileUploadSizeForRadzen();
    private string _effectiveAcceptedFileExtensions =>
        string.IsNullOrWhiteSpace(AcceptedFileExtensions)
            ? _configuration.GetAcceptedFileExtensions()
            : AcceptedFileExtensions;

    private string _effectiveMaxFileSizeDisplay =>
        string.IsNullOrWhiteSpace(MaxFileSizeDisplay)
            ? FormatFileSize(_effectiveMaxFileSize)
            : MaxFileSizeDisplay;

    private string _effectiveAllowedFileTypesDisplay =>
        string.IsNullOrWhiteSpace(AllowedFileTypesDisplay)
            ? _configuration.GetAllowedFileExtensionsDisplay()
            : AllowedFileTypesDisplay;

    private static string FormatFileSize(long bytes)
    {
        const int scale = 1024;
        string[] orders = { "GB", "MB", "KB", "Bytes" };
        long max = (long)Math.Pow(scale, orders.Length - 1);

        foreach (var order in orders)
        {
            if (bytes > max)
            {
                return $"{decimal.Divide(bytes, max):##.##} {order}";
            }

            max /= scale;
        }

        return "0 Bytes";
    }

    private async Task HandleInputFileChangeAsync(UploadChangeEventArgs args)
    {
        if (OnInputFileChange.HasDelegate)
        {
            await OnInputFileChange.InvokeAsync(args);
        }

        if (OnFilesChanged.HasDelegate)
        {
            await OnFilesChanged.InvokeAsync();
        }
    }

    private async Task HandleRemoveFileAsync(int fileIndex)
    {
        if (OnRemoveFile.HasDelegate)
        {
            await OnRemoveFile.InvokeAsync(fileIndex);
        }

        if (OnFilesChanged.HasDelegate)
        {
            await OnFilesChanged.InvokeAsync();
        }
    }

    private async Task HandleClearAllFilesAsync()
    {
        if (OnClearAllFiles.HasDelegate)
        {
            await OnClearAllFiles.InvokeAsync();
        }

        if (OnFilesChanged.HasDelegate)
        {
            await OnFilesChanged.InvokeAsync();
        }
    }
}


