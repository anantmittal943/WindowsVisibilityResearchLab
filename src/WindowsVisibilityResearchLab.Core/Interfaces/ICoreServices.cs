using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Core.Interfaces;

public interface IExperiment
{
    string Id { get; }
    string Name { get; }
    string Description { get; }
    ExperimentCategory Category { get; }
    ExperimentStatus Status { get; }

    Task InitializeAsync(ExperimentParameters? parameters, CancellationToken cancellationToken);
    Task<ExperimentResult> RunAsync(ExperimentParameters? parameters, CancellationToken cancellationToken);
    Task CancelAsync();
    Task CleanupAsync();
}

public interface IExperimentRunner
{
    IExperiment? CurrentExperiment { get; }
    bool IsRunning { get; }
    IReadOnlyList<ExperimentResult> History { get; }

    event EventHandler<ExperimentResult>? ExperimentCompleted;
    event EventHandler<(string ExperimentId, ExperimentStatus Status)>? StatusChanged;

    Task<ExperimentResult> RunExperimentAsync(
        IExperiment experiment,
        ExperimentParameters? parameters = null,
        CancellationToken cancellationToken = default);

    Task CancelCurrentAsync();
}

public interface ILabLogger
{
    event EventHandler<StructuredLogEntry>? LogAdded;

    void Log(
        LogLevelEntry level,
        string module,
        string eventName,
        string message,
        string? experimentId = null,
        Exception? exception = null);

    IReadOnlyList<StructuredLogEntry> GetEntries();
    void Clear();
}

public interface ISettingsService
{
    AppSettings Current { get; }
    string SettingsFilePath { get; }
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(CancellationToken cancellationToken = default);
    Task<AppSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default);
}

public interface ISecretStore
{
    Task SaveSecretAsync(string provider, string secret, bool ephemeralOnly = false, CancellationToken cancellationToken = default);
    Task<string?> LoadSecretAsync(string provider, CancellationToken cancellationToken = default);
    Task DeleteSecretAsync(string provider, CancellationToken cancellationToken = default);
    bool HasSecret(string provider);
    bool IsEphemeral(string provider);
    IReadOnlyList<string> ListConfiguredProviders();
}

public interface IReportService
{
    string ReportsDirectory { get; }
    Task ExportResultToJsonAsync(ExperimentResult result, string filePath, CancellationToken cancellationToken = default);
    Task ExportResultToMarkdownAsync(ExperimentResult result, string filePath, CancellationToken cancellationToken = default);
    Task ExportLogsToJsonAsync(IEnumerable<StructuredLogEntry> entries, string filePath, CancellationToken cancellationToken = default);
    Task ExportLogsToMarkdownAsync(IEnumerable<StructuredLogEntry> entries, string filePath, CancellationToken cancellationToken = default);
}
