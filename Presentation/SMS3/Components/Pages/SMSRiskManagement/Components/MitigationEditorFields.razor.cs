using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Radzen;
using Radzen.Blazor;
using SMS_Domain.Entities;
using SMS_Domain.Enums;
using SMS_Domain.ValueObjects;
using System.Text.RegularExpressions;
namespace SMS3.Components.Pages.SMSRiskManagement.Components;

public partial class MitigationEditorFields
{

[Parameter] public Mitigation Model { get; set; } = default!;
    [Parameter] public bool DisableInputs { get; set; }
    [Parameter] public bool EnableStatusEdit { get; set; } = true;
    [Parameter] public bool ShowGuidancePanel { get; set; }
    [Parameter] public IEnumerable<string> ControlTypeOptions { get; set; } = Enumerable.Empty<string>();
    [Parameter] public IEnumerable<MitigationStatus> StatusOptions { get; set; } = Enumerable.Empty<MitigationStatus>();
    [Parameter] public IEnumerable<string> DepartmentOptions { get; set; } = Enumerable.Empty<string>();

    public string AssignedToEmailValidationMessage { get; set; } = string.Empty;

    private bool IsMitigationNameInvalid => string.IsNullOrWhiteSpace(Model?.Name);

    private bool IsMitigationDescriptionInvalid => string.IsNullOrWhiteSpace(Model?.Description);

    private bool IsAssignedToEmailInvalid
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Model?.AssignedTo))
            {
                return true;
            }

            var emailResult = Email.Create(Model.AssignedTo);
            return emailResult.IsFailure;
        }
    }

    public void OnAssignedToEmailInput(ChangeEventArgs args)
    {
        var email = args.Value?.ToString() ?? string.Empty;
        Model.AssignedTo = email;

        if (!string.IsNullOrWhiteSpace(email) && !IsValidEmail(email))
        {
            AssignedToEmailValidationMessage = "Please enter a valid email address (RFC 5322 compliant)";
        }
        else
        {
            AssignedToEmailValidationMessage = string.Empty;
        }

        StateHasChanged();
    }

    private static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var pattern = @"^[a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*$";
        return Regex.IsMatch(email, pattern, RegexOptions.IgnoreCase);
    }
}


