using System.ComponentModel.DataAnnotations;

namespace SMS3.Components.Pages.SMSRiskManagement.Models;

/// <summary>
/// Step 1: System Description and 5M Framework Analysis
/// </summary>
public class Step1Model
{
    #region System Overview Properties

    [Display(Name = "Lead Assessor")]
    public string LeadAssessor { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "System Description cannot exceed 1000 characters.")]
    [Display(Name = "System Description")]
    public string SystemDescription { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "System Boundaries cannot exceed 1000 characters.")]
    [Display(Name = "System Boundaries")]
    public string SystemBoundaries { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "System Purpose cannot exceed 1000 characters.")]
    [Display(Name = "System Purpose")]
    public string SystemPurpose { get; set; } = string.Empty;

    #endregion

    #region 5M Framework Properties

    [StringLength(1000, ErrorMessage = "Personnel Factors cannot exceed 1000 characters.")]
    [Display(Name = "Personnel Factors")]
    public string FiveMPersonnel { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "Equipment Factors cannot exceed 1000 characters.")]
    [Display(Name = "Equipment Factors")]
    public string FiveMEquipment { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "Procedure Factors cannot exceed 1000 characters.")]
    [Display(Name = "Procedure Factors")]
    public string FiveMProcedures { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "Resource Factors cannot exceed 1000 characters.")]
    [Display(Name = "Resource Factors")]
    public string FiveMResources { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "Physical Environment cannot exceed 1000 characters.")]
    [Display(Name = "Physical Environment")]
    public string FiveMPhysicalEnvironment { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "Operational Environment cannot exceed 1000 characters.")]
    [Display(Name = "Operational Environment")]
    public string FiveMOperationalEnvironment { get; set; } = string.Empty;

    #endregion

    #region Stakeholder Properties

    [Display(Name = "Stakeholder Groups")]
    public string StakeholderGroups { get; set; } = string.Empty;

    [Display(Name = "Individual Stakeholders")]
    public string SelectedIndividualStakeholders { get; set; } = string.Empty;

    public List<string> SelectedStakeholderGroupIds { get; set; } = new();
    public List<string> SelectedIndividualStakeholderIds { get; set; } = new();

    #endregion

    #region Validation and Application Methods

    public (bool isValid, string message) Validate()
    {
        var hasStakeholderGroup = SelectedStakeholderGroupIds?.Any(id => !string.IsNullOrWhiteSpace(id)) == true;
        var hasIndividualStakeholder = SelectedIndividualStakeholderIds?.Any(id => !string.IsNullOrWhiteSpace(id)) == true;

        if (!hasStakeholderGroup && !hasIndividualStakeholder)
        {
            return (false, "Step 1 requires at least one Stakeholder Group or Individual Stakeholder");
        }

        return (true, "Step 1 validation passed");
    }

    public void ApplyToAssessment(RiskAssessment assessment)
    {
        assessment.SystemDescription = SystemDescription.Trim();
        assessment.SystemBoundaries = SystemBoundaries.Trim();
        assessment.SystemPurpose = SystemPurpose.Trim();
        assessment.FiveMPersonnel = FiveMPersonnel.Trim();
        assessment.FiveMEquipment = FiveMEquipment.Trim();
        assessment.FiveMProcedures = FiveMProcedures.Trim();
        assessment.FiveMResources = FiveMResources.Trim();
        assessment.FiveMOperationalEnvironment = FiveMOperationalEnvironment.Trim();
        assessment.FiveMPhysicalEnvironment = FiveMPhysicalEnvironment.Trim();

        assessment.LeadAssessorId = LeadAssessor.Trim();

        // Apply selected stakeholders to assessment (comma-delimited persistence)
        if (SelectedStakeholderGroupIds?.Any() == true)
        {
            assessment.SelectedStakeholderGroups = string.Join(",", SelectedStakeholderGroupIds);
        }

        if (SelectedIndividualStakeholderIds?.Any() == true)
        {
            assessment.SelectedIndividualStakeholders = string.Join(",", SelectedIndividualStakeholderIds);
        }
        
        assessment.CompleteStep(1);
    }

    public void LoadFromAssessment(RiskAssessment assessment)
    {
        if (assessment is null) return;

        if (string.IsNullOrEmpty(LeadAssessor)) LeadAssessor = assessment.LeadAssessorId ?? string.Empty;
        if (string.IsNullOrEmpty(SystemDescription)) SystemDescription = assessment.SystemDescription ?? string.Empty;
        if (string.IsNullOrEmpty(SystemBoundaries)) SystemBoundaries = assessment.SystemBoundaries ?? string.Empty;
        if (string.IsNullOrEmpty(SystemPurpose)) SystemPurpose = assessment.SystemPurpose ?? string.Empty;

        if (string.IsNullOrEmpty(FiveMPersonnel)) FiveMPersonnel = assessment.FiveMPersonnel ?? string.Empty;
        if (string.IsNullOrEmpty(FiveMEquipment)) FiveMEquipment = assessment.FiveMEquipment ?? string.Empty;
        if (string.IsNullOrEmpty(FiveMProcedures)) FiveMProcedures = assessment.FiveMProcedures ?? string.Empty;
        if (string.IsNullOrEmpty(FiveMResources)) FiveMResources = assessment.FiveMResources ?? string.Empty;
        if (string.IsNullOrEmpty(FiveMPhysicalEnvironment)) FiveMPhysicalEnvironment = assessment.FiveMPhysicalEnvironment ?? string.Empty;
        if (string.IsNullOrEmpty(FiveMOperationalEnvironment)) FiveMOperationalEnvironment = assessment.FiveMOperationalEnvironment ?? string.Empty;

        // Initialize collections if null
        if (SelectedStakeholderGroupIds is null)
        {
            SelectedStakeholderGroupIds = new List<string>();
        }

        if (SelectedIndividualStakeholderIds is null)
        {
            SelectedIndividualStakeholderIds = new List<string>();
        }

        // Load selected stakeholders from assessment (comma-delimited persistence)
        if (!string.IsNullOrEmpty(assessment.SelectedStakeholderGroups))
        {
            SelectedStakeholderGroupIds = assessment.SelectedStakeholderGroups
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .ToList();
        }

        if (!string.IsNullOrEmpty(assessment.SelectedIndividualStakeholders))
        {
            SelectedIndividualStakeholderIds = assessment.SelectedIndividualStakeholders
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .ToList();
        }

        // Note: Display strings (StakeholderGroups, SelectedIndividualStakeholders) will be 
        // updated by the UI component after LoadFromAssessment is called
    }
   
    #endregion

    #region Helper Classes

    public class StakeholderSelection
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Organization { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
    }

    #endregion
}
