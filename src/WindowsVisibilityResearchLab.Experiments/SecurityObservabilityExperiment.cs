using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Experiments;

public sealed class SecurityObservabilityExperiment : BaseExperiment
{
    private readonly ISecurityObservabilityService _observabilityService;
    private readonly string _installDir;

    public SecurityObservabilityExperiment(
        ILabLogger logger,
        IEnvironmentInfoService environmentInfo,
        ISecurityObservabilityService observabilityService,
        string installDir)
        : base(logger, environmentInfo)
    {
        _observabilityService = observabilityService;
        _installDir = installDir;
    }

    public override string Id => "security-observability-audit";
    public override string Name => "Security Observability Self-Audit";
    public override string Description =>
        "Collects read-only process, signature, startup, scheduled task, and Defender exclusion observability indicators.";
    public override ExperimentCategory Category => ExperimentCategory.SecurityObservability;

    protected override Task<ExperimentResult> ExecuteCoreAsync(
        ExperimentParameters? parameters,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken)
    {
        var dto = _observabilityService.CollectSnapshot(_installDir);
        var observed = new Dictionary<string, string>
        {
            ["ExecutablePath"] = dto.ExecutablePath,
            ["DigitalSignature"] = dto.DigitalSignatureStatus,
            ["StartupMethod"] = dto.StartupMethod,
            ["DefenderInspection"] = dto.DefenderInspectionStatus,
            ["CurrentPid"] = dto.CurrentPid.ToString(),
            ["ParentPid"] = dto.ParentPid?.ToString() ?? "Unknown"
        };

        foreach (var item in dto.Checklist)
        {
            observed[$"Checklist:{item.Indicator}"] = item.Status;
        }

        return Task.FromResult(new ExperimentResult
        {
            ExperimentId = Id,
            ExperimentName = Name,
            Category = Category,
            FinalStatus = ExperimentStatus.Completed,
            StartedAtUtc = startedAtUtc,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            WindowsVersion = GetWindowsVersionLabel(),
            Summary = $"Collected {dto.Checklist.Count} security observability indicators.",
            ObservedResults = observed
        });
    }
}
