using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Experiments;

public abstract class BaseExperiment : IExperiment
{
    protected readonly ILabLogger Logger;
    protected readonly IEnvironmentInfoService EnvironmentInfo;

    protected BaseExperiment(ILabLogger logger, IEnvironmentInfoService environmentInfo)
    {
        Logger = logger;
        EnvironmentInfo = environmentInfo;
    }

    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }
    public abstract ExperimentCategory Category { get; }
    public ExperimentStatus Status { get; protected set; } = ExperimentStatus.Idle;

    public virtual Task InitializeAsync(ExperimentParameters? parameters, CancellationToken cancellationToken)
    {
        Status = ExperimentStatus.Initializing;
        return Task.CompletedTask;
    }

    public async Task<ExperimentResult> RunAsync(ExperimentParameters? parameters, CancellationToken cancellationToken)
    {
        Status = ExperimentStatus.Running;
        var started = DateTimeOffset.UtcNow;
        try
        {
            var result = await ExecuteCoreAsync(parameters, started, cancellationToken).ConfigureAwait(false);
            Status = result.FinalStatus;
            return result;
        }
        catch (OperationCanceledException)
        {
            Status = ExperimentStatus.Cancelled;
            throw;
        }
        catch
        {
            Status = ExperimentStatus.Failed;
            throw;
        }
    }

    public virtual Task CancelAsync()
    {
        Status = ExperimentStatus.Cancelled;
        return Task.CompletedTask;
    }

    public virtual Task CleanupAsync() => Task.CompletedTask;

    protected abstract Task<ExperimentResult> ExecuteCoreAsync(
        ExperimentParameters? parameters,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken);

    protected string GetWindowsVersionLabel()
    {
        var snap = EnvironmentInfo.GetSnapshot(ExperimentResult.CurrentAppVersion);
        return $"{snap.WindowsVersion} (Build {snap.WindowsBuild})";
    }
}
