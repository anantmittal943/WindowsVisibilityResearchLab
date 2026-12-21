using System.Windows;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Experiments;

public sealed class CaptureCompatibilityExperiment : BaseExperiment
{
    private readonly IWindowBehaviorService _windowService;
    private readonly IScreenCaptureService _captureService;
    private ControlledSampleWindow? _sampleWindow;

    public CaptureCompatibilityExperiment(
        ILabLogger logger,
        IEnvironmentInfoService environmentInfo,
        IWindowBehaviorService windowService,
        IScreenCaptureService captureService)
        : base(logger, environmentInfo)
    {
        _windowService = windowService;
        _captureService = captureService;
    }

    public override string Id => "capture-compatibility";
    public override string Name => "Capture Compatibility Matrix";
    public override string Description =>
        "Compares sample window capture behavior across DesktopBitBlt, PrintWindow, ApplicationScreenshot, and WindowsGraphicsCapture.";
    public override ExperimentCategory Category => ExperimentCategory.ScreenCapture;

    protected override async Task<ExperimentResult> ExecuteCoreAsync(
        ExperimentParameters? parameters,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken)
    {
        var affinity = parameters?.GetValue("Affinity", DisplayAffinityMode.ExcludeFromCapture)
            ?? DisplayAffinityMode.ExcludeFromCapture;

        var dispatcher = Application.Current?.Dispatcher
            ?? throw new InvalidOperationException("WPF Application Dispatcher is required.");

        var observed = new Dictionary<string, string>();
        var apiReturns = new Dictionary<string, string>();
        byte[]? lastPng = null;

        await dispatcher.InvokeAsync(() =>
        {
            _sampleWindow = new ControlledSampleWindow($"Compatibility Matrix ({affinity})");
            _sampleWindow.Show();
            _sampleWindow.UpdateStatusText($"Compatibility Test | Affinity: {affinity}");
            var hwnd = _sampleWindow.EnsureHandle();
            var snap = _windowService.SetDisplayAffinity(hwnd, affinity);
            apiReturns["SetWindowDisplayAffinity_Error"] = snap.LastWin32Error.ToString();
        });

        await Task.Delay(250, cancellationToken).ConfigureAwait(true);

        await dispatcher.InvokeAsync(() =>
        {
            if (_sampleWindow is null)
            {
                return;
            }

            var hwnd = _sampleWindow.EnsureHandle();
            var dpiScale = EnvironmentInfo.GetSnapshot(ExperimentResult.CurrentAppVersion).DpiScale;
            int left = (int)Math.Round(_sampleWindow.Left * dpiScale);
            int top = (int)Math.Round(_sampleWindow.Top * dpiScale);
            int width = Math.Max(100, (int)Math.Round(_sampleWindow.ActualWidth * dpiScale));
            int height = Math.Max(80, (int)Math.Round(_sampleWindow.ActualHeight * dpiScale));

            foreach (var method in Enum.GetValues<CaptureMethod>())
            {
                var res = _captureService.CaptureRegionOrWindow(method, hwnd, left, top, width, height, affinity);
                apiReturns[$"{method}_Supported"] = res.IsSupported.ToString();
                apiReturns[$"{method}_Succeeded"] = res.CaptureSucceeded.ToString();
                observed[method.ToString()] = $"{res.ObservedVisibility} — {res.Notes}";
                if (res.ImagePng is not null)
                {
                    lastPng = res.ImagePng;
                }
            }

            _sampleWindow.Close();
            _sampleWindow = null;
        });

        return new ExperimentResult
        {
            ExperimentId = Id,
            ExperimentName = Name,
            Category = Category,
            FinalStatus = ExperimentStatus.Completed,
            StartedAtUtc = startedAtUtc,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            WindowsVersion = GetWindowsVersionLabel(),
            Summary = $"Evaluated {Enum.GetValues<CaptureMethod>().Length} capture methods with {affinity}.",
            Parameters = new Dictionary<string, string> { ["DisplayAffinity"] = affinity.ToString() },
            ApiReturnValues = apiReturns,
            ObservedResults = observed,
            Warnings = ["WindowsGraphicsCapture is explicitly reported as unimplemented in this pure Win32 GDI build."],
            CapturedImagePng = lastPng
        };
    }

    public override async Task CleanupAsync()
    {
        if (_sampleWindow is not null && Application.Current?.Dispatcher is not null)
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                _sampleWindow?.Close();
                _sampleWindow = null;
            });
        }
    }
}
