using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Core.Services;
using WindowsVisibilityResearchLab.Infrastructure;
using WindowsVisibilityResearchLab.Infrastructure.Logging;
using WindowsVisibilityResearchLab.Infrastructure.Reports;

namespace WindowsVisibilityResearchLab.Core.Tests;

public sealed class ExperimentRunnerAndReportingTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "WVRL_Exp_" + Guid.NewGuid().ToString("N"));

    private sealed class FakeExperiment : IExperiment
    {
        private readonly bool _waitForCancel;
        public bool CleanupCalled { get; private set; }

        public FakeExperiment(bool waitForCancel = false)
        {
            _waitForCancel = waitForCancel;
        }

        public string Id => "fake-exp";
        public string Name => "Fake Experiment";
        public string Description => "Test";
        public ExperimentCategory Category => ExperimentCategory.Overlay;
        public ExperimentStatus Status { get; private set; } = ExperimentStatus.Idle;

        public Task InitializeAsync(ExperimentParameters? parameters, CancellationToken cancellationToken)
        {
            Status = ExperimentStatus.Initializing;
            return Task.CompletedTask;
        }

        public async Task<ExperimentResult> RunAsync(ExperimentParameters? parameters, CancellationToken cancellationToken)
        {
            Status = ExperimentStatus.Running;
            if (_waitForCancel)
            {
                await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            }

            Status = ExperimentStatus.Completed;
            return new ExperimentResult
            {
                ExperimentId = Id,
                ExperimentName = Name,
                Category = Category,
                FinalStatus = ExperimentStatus.Completed,
                StartedAtUtc = DateTimeOffset.UtcNow,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                Summary = "Success"
            };
        }

        public Task CancelAsync()
        {
            Status = ExperimentStatus.Cancelled;
            return Task.CompletedTask;
        }

        public Task CleanupAsync()
        {
            CleanupCalled = true;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task RunExperiment_CompletesAndRunsCleanup()
    {
        var paths = new LabPaths(_tempDir);
        var logger = new LabLogger(paths);
        var runner = new ExperimentRunner(logger);
        var exp = new FakeExperiment();

        var result = await runner.RunExperimentAsync(exp);

        Assert.Equal(ExperimentStatus.Completed, result.FinalStatus);
        Assert.True(exp.CleanupCalled);
        Assert.Single(runner.History);
    }

    [Fact]
    public async Task CancelExperiment_ProducesCancelledStatusAndRunsCleanup()
    {
        var paths = new LabPaths(_tempDir);
        var logger = new LabLogger(paths);
        var runner = new ExperimentRunner(logger);
        var exp = new FakeExperiment(waitForCancel: true);

        using var cts = new CancellationTokenSource(100);
        var result = await runner.RunExperimentAsync(exp, cancellationToken: cts.Token);

        Assert.Equal(ExperimentStatus.Cancelled, result.FinalStatus);
        Assert.True(exp.CleanupCalled);
    }

    [Fact]
    public async Task ReportAndLogger_ExportJsonAndMarkdown()
    {
        var paths = new LabPaths(_tempDir);
        var logger = new LabLogger(paths);
        var reports = new ReportService(paths);

        logger.Log(LogLevelEntry.Information, "TestModule", "TestEvent", "Hello structured log");
        Assert.Single(logger.GetEntries());

        var result = new ExperimentResult
        {
            ExperimentId = "exp-1",
            ExperimentName = "Test Report",
            Category = ExperimentCategory.ScreenCapture,
            FinalStatus = ExperimentStatus.Completed,
            StartedAtUtc = DateTimeOffset.UtcNow,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            Summary = "All good"
        };

        var jsonPath = Path.Combine(reports.ReportsDirectory, "r.json");
        var mdPath = Path.Combine(reports.ReportsDirectory, "r.md");
        var logMdPath = Path.Combine(reports.ReportsDirectory, "logs.md");

        await reports.ExportResultToJsonAsync(result, jsonPath);
        await reports.ExportResultToMarkdownAsync(result, mdPath);
        await reports.ExportLogsToMarkdownAsync(logger.GetEntries(), logMdPath);

        Assert.True(File.Exists(jsonPath));
        Assert.Contains("Test Report", await File.ReadAllTextAsync(mdPath));
        Assert.Contains("Hello structured log", await File.ReadAllTextAsync(logMdPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
