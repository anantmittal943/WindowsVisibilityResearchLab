using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Experiments;

public sealed class PackagingComparisonExperiment : BaseExperiment
{
    private readonly IPackagingInspectorService _packagingService;
    private readonly string _workspaceDir;

    public PackagingComparisonExperiment(
        ILabLogger logger,
        IEnvironmentInfoService environmentInfo,
        IPackagingInspectorService packagingService,
        string workspaceDir)
        : base(logger, environmentInfo)
    {
        _packagingService = packagingService;
        _workspaceDir = workspaceDir;
    }

    public override string Id => "dotnet-packaging-comparison";
    public override string Name => ".NET Deployment & Single-File Packaging";
    public override string Description =>
        "Publishes a sample .NET console app in Framework-Dependent, Self-Contained, and Single-File modes and compares size, markers, and startup.";
    public override ExperimentCategory Category => ExperimentCategory.Packaging;

    protected override async Task<ExperimentResult> ExecuteCoreAsync(
        ExperimentParameters? parameters,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken)
    {
        var profiles = await _packagingService.RunPackagingComparisonAsync(_workspaceDir, cancellationToken)
            .ConfigureAwait(false);

        var observed = new Dictionary<string, string>();
        foreach (var p in profiles)
        {
            observed[p.ModeName] =
                $"Total={p.TotalOutputBytes / 1024.0:F1} KB | Exe={p.MainExecutableBytes / 1024.0:F1} KB | Files={p.FileCount} | Startup={p.StartupDuration?.TotalMilliseconds:F1} ms | Markers=[{string.Join(", ", p.EmbeddedIndicators)}]";
        }

        return new ExperimentResult
        {
            ExperimentId = Id,
            ExperimentName = Name,
            Category = Category,
            FinalStatus = ExperimentStatus.Completed,
            StartedAtUtc = startedAtUtc,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            WindowsVersion = GetWindowsVersionLabel(),
            Summary = $"Compared {profiles.Count} .NET packaging profiles.",
            ObservedResults = observed
        };
    }
}
