using System.Windows;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Experiments;

public sealed class DisplayAffinityExperiment : BaseExperiment
{
    private readonly IWindowBehaviorService _windowService;
    private readonly IScreenCaptureService _captureService;
    private ControlledSampleWindow? _sampleWindow;

    public DisplayAffinityExperiment(
        ILabLogger logger,
        IEnvironmentInfoService environmentInfo,
        IWindowBehaviorService windowService,
        IScreenCaptureService captureService)
        : base(logger, environmentInfo)
    {
        _windowService = windowService;
        _captureService = captureService;
    }

    public override string Id => "capture-display-affinity";
    public override string Name => "Screen Capture & Display Affinity";
    public override string Description =>
        "Creates a controlled sample window, applies SetWindowDisplayAffinity (WDA_NONE, WDA_MONITOR, WDA_EXCLUDEFROMCAPTURE), and captures it.";
    public override ExperimentCategory Category => ExperimentCategory.ScreenCapture;

    protected override async Task<ExperimentResult> ExecuteCoreAsync(
        ExperimentParameters? parameters,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken)
    {
        var affinity = parameters?.GetValue("Affinity", DisplayAffinityMode.None) ?? DisplayAffinityMode.None;
        var method = parameters?.GetValue("CaptureMethod", CaptureMethod.DesktopBitBlt) ?? CaptureMethod.DesktopBitBlt;
        var keepOpen = parameters?.GetValue("KeepSampleWindow", false) ?? false;

        var dispatcher = Application.Current?.Dispatcher
            ?? throw new InvalidOperationException("WPF Application Dispatcher is required for window experiments.");

        CaptureTestResult? captureResult = null;
        WindowStyleSnapshot? styleSnap = null;

        await dispatcher.InvokeAsync(() =>
        {
            _sampleWindow = new ControlledSampleWindow($"Sample Window ({affinity})");
            _sampleWindow.Show();
            _sampleWindow.UpdateStatusText($"Affinity: {affinity} | Method: {method}");
            var hwnd = _sampleWindow.EnsureHandle();

            styleSnap = _windowService.SetDisplayAffinity(hwnd, affinity);
            Logger.Log(LogLevelEntry.Information, nameof(DisplayAffinityExperiment), "SetDisplayAffinity",
                $"Applied {affinity} to HWND 0x{hwnd:X}. LastError={styleSnap.LastWin32Error}", Id);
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

            captureResult = _captureService.CaptureRegionOrWindow(method, hwnd, left, top, width, height, affinity);

            if (!keepOpen)
            {
                _sampleWindow.Close();
                _sampleWindow = null;
            }
        });

        var errors = new List<string>();
        if (styleSnap is { LastWin32Error: not 0 })
        {
            errors.Add($"SetWindowDisplayAffinity error {styleSnap.LastWin32Error}: {styleSnap.ErrorMessage}");
        }
        if (captureResult is { CaptureSucceeded: false })
        {
            errors.Add($"Capture ({method}) failed/unsupported: {captureResult.Notes} (Win32Error={captureResult.CaptureWin32Error})");
        }

        return new ExperimentResult
        {
            ExperimentId = Id,
            ExperimentName = Name,
            Category = Category,
            FinalStatus = errors.Count == 0 ? ExperimentStatus.Completed : ExperimentStatus.Completed,
            StartedAtUtc = startedAtUtc,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            WindowsVersion = GetWindowsVersionLabel(),
            Summary = captureResult?.ObservedVisibility ?? "No capture result produced.",
            Parameters = new Dictionary<string, string>
            {
                ["DisplayAffinity"] = affinity.ToString(),
                ["CaptureMethod"] = method.ToString()
            },
            ApiReturnValues = new Dictionary<string, string>
            {
                ["SetWindowDisplayAffinity_Error"] = styleSnap?.LastWin32Error.ToString() ?? "N/A",
                ["AppliedAffinity"] = styleSnap?.DisplayAffinity.ToString() ?? "N/A",
                ["CaptureSucceeded"] = captureResult?.CaptureSucceeded.ToString() ?? "False",
                ["CaptureWin32Error"] = captureResult?.CaptureWin32Error.ToString() ?? "N/A"
            },
            ObservedResults = new Dictionary<string, string>
            {
                ["ExpectedVisibility"] = captureResult?.ExpectedVisibility ?? "N/A",
                ["ObservedVisibility"] = captureResult?.ObservedVisibility ?? "N/A",
                ["Notes"] = captureResult?.Notes ?? string.Empty
            },
            Warnings =
            [
                "SetWindowDisplayAffinity is NOT a security boundary and does not protect against cameras, hardware capture cards, or kernel/driver-level capture."
            ],
            Errors = errors,
            CapturedImagePng = captureResult?.ImagePng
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
