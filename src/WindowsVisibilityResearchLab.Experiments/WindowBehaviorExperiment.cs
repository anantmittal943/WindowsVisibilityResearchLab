using System.Windows;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Experiments;

public sealed class WindowBehaviorExperiment : BaseExperiment
{
    private readonly IWindowBehaviorService _windowService;
    private ControlledSampleWindow? _sampleWindow;

    public WindowBehaviorExperiment(
        ILabLogger logger,
        IEnvironmentInfoService environmentInfo,
        IWindowBehaviorService windowService)
        : base(logger, environmentInfo)
    {
        _windowService = windowService;
    }

    public override string Id => "window-behavior-styles";
    public override string Name => "Window Extended Style & Activation Lab";
    public override string Description =>
        "Applies WS_EX_TOPMOST, WS_EX_TOOLWINDOW, WS_EX_NOACTIVATE, or WS_EX_LAYERED to a controlled sample window and inspects resulting flags.";
    public override ExperimentCategory Category => ExperimentCategory.WindowBehavior;

    protected override async Task<ExperimentResult> ExecuteCoreAsync(
        ExperimentParameters? parameters,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken)
    {
        var exStyleFlag = parameters?.GetValue("ExStyleFlag", 0x00000008u) ?? 0x00000008u;
        var styleName = parameters?.GetValue("StyleName", "WS_EX_TOPMOST") ?? "WS_EX_TOPMOST";
        var enable = parameters?.GetValue("Enable", true) ?? true;

        var dispatcher = Application.Current?.Dispatcher
            ?? throw new InvalidOperationException("WPF Application Dispatcher is required.");

        WindowStyleSnapshot? before = null;
        WindowStyleSnapshot? after = null;
        WindowStyleSnapshot? reset = null;

        await dispatcher.InvokeAsync(() =>
        {
            _sampleWindow = new ControlledSampleWindow($"Style Test: {styleName}");
            _sampleWindow.Show();
            var hwnd = _sampleWindow.EnsureHandle();

            before = _windowService.GetSnapshot(hwnd);
            after = _windowService.ApplyExtendedStyle(hwnd, exStyleFlag, enable);
            reset = _windowService.ResetToNormal(hwnd);

            _sampleWindow.Close();
            _sampleWindow = null;
        });

        await Task.Delay(50, cancellationToken).ConfigureAwait(true);

        var errors = new List<string>();
        if (after is { LastWin32Error: not 0 })
        {
            errors.Add($"Win32 error {after.LastWin32Error}: {after.ErrorMessage}");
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
            Summary = $"Tested {styleName} (0x{exStyleFlag:X8}, enable={enable}) on sample window.",
            Parameters = new Dictionary<string, string>
            {
                ["StyleName"] = styleName,
                ["ExStyleFlag"] = $"0x{exStyleFlag:X8}",
                ["Enable"] = enable.ToString()
            },
            ApiReturnValues = new Dictionary<string, string>
            {
                ["Before_ExStyle"] = $"0x{before?.ExtendedStyleFlags ?? 0:X8}",
                ["After_ExStyle"] = $"0x{after?.ExtendedStyleFlags ?? 0:X8}",
                ["Reset_ExStyle"] = $"0x{reset?.ExtendedStyleFlags ?? 0:X8}",
                ["LastWin32Error"] = (after?.LastWin32Error ?? 0).ToString()
            },
            ObservedResults = new Dictionary<string, string>
            {
                ["IsTopmost"] = (after?.IsTopmost ?? false).ToString(),
                ["IsToolWindow"] = (after?.IsToolWindow ?? false).ToString(),
                ["IsNoActivate"] = (after?.IsNoActivate ?? false).ToString(),
                ["IsLayered"] = (after?.IsLayered ?? false).ToString()
            },
            Errors = errors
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
