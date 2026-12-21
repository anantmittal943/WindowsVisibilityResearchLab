using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Core.Services;

public sealed class ExperimentRunner : IExperimentRunner
{
    private readonly ILabLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<ExperimentResult> _history = [];
    private CancellationTokenSource? _activeCts;

    public ExperimentRunner(ILabLogger logger)
    {
        _logger = logger;
    }

    public IExperiment? CurrentExperiment { get; private set; }
    public bool IsRunning => CurrentExperiment is not null;
    public IReadOnlyList<ExperimentResult> History
    {
        get
        {
            lock (_history)
            {
                return _history.ToList();
            }
        }
    }

    public event EventHandler<ExperimentResult>? ExperimentCompleted;
    public event EventHandler<(string ExperimentId, ExperimentStatus Status)>? StatusChanged;

    public async Task<ExperimentResult> RunExperimentAsync(
        IExperiment experiment,
        ExperimentParameters? parameters = null,
        CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Another experiment is already running.");
        }

        var startedAt = DateTimeOffset.UtcNow;
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _activeCts = linkedCts;
        CurrentExperiment = experiment;

        ExperimentResult result;
        try
        {
            StatusChanged?.Invoke(this, (experiment.Id, ExperimentStatus.Initializing));
            _logger.Log(LogLevelEntry.Information, "ExperimentRunner", "Initialize", $"Initializing experiment '{experiment.Name}'.", experiment.Id);
            await experiment.InitializeAsync(parameters, linkedCts.Token).ConfigureAwait(false);

            StatusChanged?.Invoke(this, (experiment.Id, ExperimentStatus.Running));
            _logger.Log(LogLevelEntry.Information, "ExperimentRunner", "Run", $"Running experiment '{experiment.Name}'.", experiment.Id);
            result = await experiment.RunAsync(parameters, linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.Log(LogLevelEntry.Warning, "ExperimentRunner", "Cancelled", $"Experiment '{experiment.Name}' was cancelled.", experiment.Id);
            result = new ExperimentResult
            {
                ExperimentId = experiment.Id,
                ExperimentName = experiment.Name,
                Category = experiment.Category,
                FinalStatus = ExperimentStatus.Cancelled,
                StartedAtUtc = startedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                Summary = "Experiment was cancelled by user or caller."
            };
        }
        catch (Exception ex)
        {
            _logger.Log(LogLevelEntry.Error, "ExperimentRunner", "Failed", $"Experiment '{experiment.Name}' failed: {ex.Message}", experiment.Id, ex);
            result = new ExperimentResult
            {
                ExperimentId = experiment.Id,
                ExperimentName = experiment.Name,
                Category = experiment.Category,
                FinalStatus = ExperimentStatus.Failed,
                StartedAtUtc = startedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                Summary = $"Experiment failed: {ex.Message}",
                Errors = [ex.ToString()]
            };
        }
        finally
        {
            try
            {
                await experiment.CleanupAsync().ConfigureAwait(false);
            }
            catch (Exception cleanupEx)
            {
                _logger.Log(LogLevelEntry.Warning, "ExperimentRunner", "CleanupError", $"Cleanup error for '{experiment.Name}': {cleanupEx.Message}", experiment.Id, cleanupEx);
            }

            CurrentExperiment = null;
            _activeCts = null;
            _gate.Release();
        }

        lock (_history)
        {
            _history.Insert(0, result);
        }

        StatusChanged?.Invoke(this, (experiment.Id, result.FinalStatus));
        ExperimentCompleted?.Invoke(this, result);
        return result;
    }

    public async Task CancelCurrentAsync()
    {
        var experiment = CurrentExperiment;
        var cts = _activeCts;
        if (cts is not null && !cts.IsCancellationRequested)
        {
            cts.Cancel();
        }

        if (experiment is not null)
        {
            await experiment.CancelAsync().ConfigureAwait(false);
        }
    }
}
