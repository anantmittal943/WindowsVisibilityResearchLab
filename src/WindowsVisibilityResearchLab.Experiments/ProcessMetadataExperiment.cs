using System.IO;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Experiments;

public sealed class ProcessMetadataExperiment : BaseExperiment
{
    private readonly IProcessInspectorService _processInspector;

    public ProcessMetadataExperiment(
        ILabLogger logger,
        IEnvironmentInfoService environmentInfo,
        IProcessInspectorService processInspector)
        : base(logger, environmentInfo)
    {
        _processInspector = processInspector;
    }

    public override string Id => "process-metadata-baseline";
    public override string Name => "Process & System32 RuntimeBroker Baseline";
    public override string Description =>
        "Performs read-only inspection of the current process and genuine C:\\Windows\\System32\\RuntimeBroker.exe for metadata comparison.";
    public override ExperimentCategory Category => ExperimentCategory.ProcessMetadata;

    protected override Task<ExperimentResult> ExecuteCoreAsync(
        ExperimentParameters? parameters,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken)
    {
        var selfMeta = _processInspector.InspectProcessById(Environment.ProcessId);
        var systemBrokerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "RuntimeBroker.exe");
        var brokerMeta = _processInspector.InspectFile(systemBrokerPath);

        return Task.FromResult(new ExperimentResult
        {
            ExperimentId = Id,
            ExperimentName = Name,
            Category = Category,
            FinalStatus = ExperimentStatus.Completed,
            StartedAtUtc = startedAtUtc,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            WindowsVersion = GetWindowsVersionLabel(),
            Summary = $"Inspected self PID {Environment.ProcessId} and {systemBrokerPath}.",
            ObservedResults = new Dictionary<string, string>
            {
                ["Self_ExePath"] = selfMeta?.ExecutablePath ?? "N/A",
                ["Self_Authenticode"] = selfMeta?.AuthenticodeStatus ?? "N/A",
                ["Self_SHA256"] = selfMeta?.Sha256Hash ?? "N/A",
                ["SystemRuntimeBroker_Exists"] = (brokerMeta is not null).ToString(),
                ["SystemRuntimeBroker_SizeBytes"] = brokerMeta?.FileSizeBytes?.ToString() ?? "N/A",
                ["SystemRuntimeBroker_Company"] = brokerMeta?.CompanyName ?? "N/A",
                ["SystemRuntimeBroker_Authenticode"] = brokerMeta?.AuthenticodeStatus ?? "N/A",
                ["SystemRuntimeBroker_SHA256"] = brokerMeta?.Sha256Hash ?? "N/A"
            }
        });
    }
}
