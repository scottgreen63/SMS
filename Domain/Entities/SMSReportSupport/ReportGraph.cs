namespace SMS_Domain.Entities;

/// <summary>
/// Complete report aggregate graph used to reason about report ownership,
/// related workflow records, and graph-wide operations such as record locking.
/// </summary>
public sealed class ReportGraph
{
    private readonly List<Hazard> _hazards = new();
    private readonly List<HazardFile> _hazardFiles = new();
    private readonly List<HazardLocation> _hazardLocations = new();
    private readonly List<HazardReportTracking> _hazardReportTrackings = new();
    private readonly List<ReportValidation> _validations = new();
    private readonly List<Investigation> _investigations = new();
    private readonly List<Interview> _interviews = new();
    private readonly List<RiskAssessment> _riskAssessments = new();
    private readonly List<RiskAnalysis> _riskAnalyses = new();
    private readonly List<ScoringPanel> _scoringPanels = new();
    private readonly List<Mitigation> _mitigations = new();
    private readonly List<MitigationAssignment> _mitigationAssignments = new();
    private readonly List<AirportSharedDataset> _airportSharedDatasets = new();

    private ReportGraph(Report report)
    {
        Report = report ?? throw new ArgumentNullException(nameof(report));
        ReportCode = report.Code?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(ReportCode))
        {
            throw new ArgumentException("The report must have a code.", nameof(report));
        }
    }

    public Report Report { get; }
    public string ReportCode { get; }

    public IReadOnlyList<Hazard> Hazards => _hazards.AsReadOnly();
    public IReadOnlyList<HazardFile> HazardFiles => _hazardFiles.AsReadOnly();
    public IReadOnlyList<HazardLocation> HazardLocations => _hazardLocations.AsReadOnly();
    public IReadOnlyList<HazardReportTracking> HazardReportTrackings => _hazardReportTrackings.AsReadOnly();
    public IReadOnlyList<ReportValidation> Validations => _validations.AsReadOnly();
    public IReadOnlyList<Investigation> Investigations => _investigations.AsReadOnly();
    public IReadOnlyList<Interview> Interviews => _interviews.AsReadOnly();
    public IReadOnlyList<RiskAssessment> RiskAssessments => _riskAssessments.AsReadOnly();
    public IReadOnlyList<RiskAnalysis> RiskAnalyses => _riskAnalyses.AsReadOnly();
    public IReadOnlyList<ScoringPanel> ScoringPanels => _scoringPanels.AsReadOnly();
    public IReadOnlyList<Mitigation> Mitigations => _mitigations.AsReadOnly();
    public IReadOnlyList<MitigationAssignment> MitigationAssignments => _mitigationAssignments.AsReadOnly();
    public IReadOnlyList<AirportSharedDataset> AirportSharedDatasets => _airportSharedDatasets.AsReadOnly();

    public static ReportGraph Create(Report report) => new(report);

    public ReportGraph AddHazard(Hazard hazard)
    {
        EnsureReportCode(hazard?.ReportCode, nameof(hazard));
        AddUnique(_hazards, hazard, x => x.Code);
        return this;
    }

    public ReportGraph AddHazardFile(HazardFile hazardFile)
    {
        ArgumentNullException.ThrowIfNull(hazardFile);
        EnsureHazard(hazardFile.HazardCode, nameof(hazardFile));
        if (!string.IsNullOrWhiteSpace(hazardFile.ReportCode))
        {
            EnsureReportCode(hazardFile.ReportCode, nameof(hazardFile));
        }

        AddUnique(_hazardFiles, hazardFile, x => x.Code);
        return this;
    }

    public ReportGraph AddHazardLocation(HazardLocation hazardLocation)
    {
        ArgumentNullException.ThrowIfNull(hazardLocation);
        EnsureHazard(hazardLocation.HazardCode, nameof(hazardLocation));
        AddUnique(_hazardLocations, hazardLocation, x => x.Code);
        return this;
    }

    public ReportGraph AddHazardReportTracking(HazardReportTracking tracking)
    {
        ArgumentNullException.ThrowIfNull(tracking);
        EnsureHazard(tracking.HazardCode, nameof(tracking));
        if (!string.IsNullOrWhiteSpace(tracking.ReportCode))
        {
            EnsureReportCode(tracking.ReportCode, nameof(tracking));
        }

        AddUnique(_hazardReportTrackings, tracking, x => x.TrackingCode);
        return this;
    }

    public ReportGraph AddValidation(ReportValidation validation)
    {
        EnsureReportCode(validation?.ReportCode, nameof(validation));
        AddUnique(_validations, validation, x => x.Code);
        return this;
    }

    public ReportGraph AddInvestigation(Investigation investigation)
    {
        ArgumentNullException.ThrowIfNull(investigation);
        EnsureHazard(investigation.HazardCode, nameof(investigation));
        if (!string.IsNullOrWhiteSpace(investigation.ReportCode))
        {
            EnsureReportCode(investigation.ReportCode, nameof(investigation));
        }

        AddUnique(_investigations, investigation, x => x.Code);
        return this;
    }

    public ReportGraph AddInterview(Interview interview)
    {
        ArgumentNullException.ThrowIfNull(interview);
        EnsureInvestigation(interview.InvestigationCode, nameof(interview));
        AddUnique(_interviews, interview, x => x.Code);
        return this;
    }

    public ReportGraph AddRiskAssessment(RiskAssessment riskAssessment)
    {
        EnsureReportCode(riskAssessment?.ReportCode, nameof(riskAssessment));
        EnsureHazard(riskAssessment?.HazardCode ?? riskAssessment?.PrimaryHazardId, nameof(riskAssessment));
        AddUnique(_riskAssessments, riskAssessment, x => x.Code);
        return this;
    }

    public ReportGraph AddRiskAnalysis(RiskAnalysis riskAnalysis)
    {
        ArgumentNullException.ThrowIfNull(riskAnalysis);
        EnsureHazard(riskAnalysis.HazardCode, nameof(riskAnalysis));
        EnsureRiskAssessment(riskAnalysis.RiskAssessmentCode, nameof(riskAnalysis));
        AddUnique(_riskAnalyses, riskAnalysis, x => x.Code);
        return this;
    }

    public ReportGraph AddScoringPanel(ScoringPanel scoringPanel)
    {
        ArgumentNullException.ThrowIfNull(scoringPanel);
        EnsureHazard(scoringPanel.HazardCode, nameof(scoringPanel));
        EnsureRiskAssessment(scoringPanel.RiskAssessmentCode, nameof(scoringPanel));
        AddUnique(_scoringPanels, scoringPanel, x => x.Code);
        return this;
    }

    public ReportGraph AddMitigation(Mitigation mitigation)
    {
        ArgumentNullException.ThrowIfNull(mitigation);
        EnsureHazard(mitigation.HazardCode, nameof(mitigation));
        EnsureRiskAssessment(mitigation.RiskAssessmentCode, nameof(mitigation));
        if (!string.IsNullOrWhiteSpace(mitigation.ReportCode))
        {
            EnsureReportCode(mitigation.ReportCode, nameof(mitigation));
        }

        AddUnique(_mitigations, mitigation, x => x.Code);
        return this;
    }

    public ReportGraph AddMitigationAssignment(MitigationAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        EnsureMitigation(assignment.MitigationCode, nameof(assignment));
        AddUnique(_mitigationAssignments, assignment, x => x.Code);
        return this;
    }

    private void EnsureHazard(string? hazardCode, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(hazardCode)
            || !_hazards.Any(x => string.Equals(x.Code, hazardCode.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException(
                $"The {parameterName} does not belong to a hazard in report '{ReportCode}'.",
                parameterName);
        }
    }

    private void EnsureInvestigation(string? investigationCode, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(investigationCode)
            || !_investigations.Any(x => string.Equals(x.Code, investigationCode.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException(
                $"The {parameterName} does not belong to an investigation in report '{ReportCode}'.",
                parameterName);
        }
    }

    private void EnsureRiskAssessment(string? riskAssessmentCode, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(riskAssessmentCode)
            || !_riskAssessments.Any(x => string.Equals(x.Code, riskAssessmentCode.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException(
                $"The {parameterName} does not belong to a risk assessment in report '{ReportCode}'.",
                parameterName);
        }
    }

    private void EnsureMitigation(string? mitigationCode, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(mitigationCode)
            || !_mitigations.Any(x => string.Equals(x.Code, mitigationCode.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException(
                $"The {parameterName} does not belong to a mitigation in report '{ReportCode}'.",
                parameterName);
        }
    }

    public ReportGraph AddAirportSharedDataset(AirportSharedDataset dataset)
    {
        EnsureReportCode(dataset?.ReportCode, nameof(dataset));
        AddUnique(_airportSharedDatasets, dataset, x => x.Code);
        return this;
    }

    private void EnsureReportCode(string? childReportCode, string parameterName)
    {
        if (!string.Equals(childReportCode?.Trim(), ReportCode, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"The {parameterName} does not belong to report '{ReportCode}'.",
                parameterName);
        }
    }

    private static void AddUnique<T>(ICollection<T> collection, T item, Func<T, string?> codeSelector)
    {
        ArgumentNullException.ThrowIfNull(item);

        var code = codeSelector(item)?.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new ArgumentException("A report graph entity must have a code.", nameof(item));
        }

        if (!collection.Any(existing => string.Equals(codeSelector(existing)?.Trim(), code, StringComparison.OrdinalIgnoreCase)))
        {
            collection.Add(item);
        }
    }
}
