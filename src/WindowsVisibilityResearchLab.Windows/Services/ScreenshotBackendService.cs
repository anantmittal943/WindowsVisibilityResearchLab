using System.Diagnostics;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Windows.Native;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class ScreenshotBackendService : IScreenshotBackendService
{
    private readonly IScreenCaptureService _gdiService;
    private readonly ICdpService _cdpService;
    private readonly ExtensionBridgeService _extensionBridge;
    private readonly ISettingsService _settingsService;

    public ScreenshotBackendService(
        IScreenCaptureService gdiService,
        ICdpService cdpService,
        ExtensionBridgeService extensionBridge,
        ISettingsService settingsService)
    {
        _gdiService = gdiService;
        _cdpService = cdpService;
        _extensionBridge = extensionBridge;
        _settingsService = settingsService;
    }

    public async Task<ScreenshotBackendResult> CaptureAsync(
        ScreenshotBackendKind backend,
        ScreenshotCaptureMode mode,
        nint excludeHwnd,
        int regionLeft = 0,
        int regionTop = 0,
        int regionWidth = 0,
        int regionHeight = 0,
        CancellationToken cancellationToken = default)
    {
        if (backend == ScreenshotBackendKind.Automatic)
        {
            return await CaptureAutomaticAsync(mode, excludeHwnd, regionLeft, regionTop, regionWidth, regionHeight, cancellationToken)
                .ConfigureAwait(false);
        }

        return await CaptureSingleBackendAsync(backend, mode, excludeHwnd, regionLeft, regionTop, regionWidth, regionHeight, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<ScreenshotBackendResult> CaptureAutomaticAsync(
        ScreenshotCaptureMode mode,
        nint excludeHwnd,
        int regionLeft,
        int regionTop,
        int regionWidth,
        int regionHeight,
        CancellationToken cancellationToken)
    {
        if (mode == ScreenshotCaptureMode.SelectedRegion)
        {
            var bitBlt = await CaptureSingleBackendAsync(ScreenshotBackendKind.GdiBitBlt, mode, excludeHwnd, regionLeft, regionTop, regionWidth, regionHeight, cancellationToken)
                .ConfigureAwait(false);
            if (bitBlt.Success) return bitBlt;

            var dxgi = await CaptureSingleBackendAsync(ScreenshotBackendKind.DxgiDesktopDuplication, mode, excludeHwnd, regionLeft, regionTop, regionWidth, regionHeight, cancellationToken)
                .ConfigureAwait(false);
            return dxgi.Success ? dxgi : bitBlt;
        }

        if (mode == ScreenshotCaptureMode.ActiveBrowserContent)
        {
            var cdp = await CaptureSingleBackendAsync(ScreenshotBackendKind.CdpBrowserScreenshot, mode, excludeHwnd, 0, 0, 0, 0, cancellationToken)
                .ConfigureAwait(false);
            if (cdp.Success) return cdp;

            var ext = _extensionBridge.ReadLatestScreenshotCapture();
            if (ext.Success) return ext;

            var gdiBrowser = await CaptureSingleBackendAsync(ScreenshotBackendKind.GdiBitBlt, mode, excludeHwnd, 0, 0, 0, 0, cancellationToken)
                .ConfigureAwait(false);
            return gdiBrowser;
        }

        // ActiveWindow or FullDesktop: prefer WGC -> GDI BitBlt -> PrintWindow (rejecting black frames!)
        var wgc = await CaptureSingleBackendAsync(ScreenshotBackendKind.WindowsGraphicsCapture, mode, excludeHwnd, regionLeft, regionTop, regionWidth, regionHeight, cancellationToken)
            .ConfigureAwait(false);
        if (wgc.Success) return wgc;

        var gdi = await CaptureSingleBackendAsync(ScreenshotBackendKind.GdiBitBlt, mode, excludeHwnd, regionLeft, regionTop, regionWidth, regionHeight, cancellationToken)
            .ConfigureAwait(false);
        if (gdi.Success) return gdi;

        return await CaptureSingleBackendAsync(ScreenshotBackendKind.PrintWindow, mode, excludeHwnd, regionLeft, regionTop, regionWidth, regionHeight, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<ScreenshotBackendResult> CaptureSingleBackendAsync(
        ScreenshotBackendKind backend,
        ScreenshotCaptureMode mode,
        nint excludeHwnd,
        int regionLeft,
        int regionTop,
        int regionWidth,
        int regionHeight,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var targetHwnd = FindTargetWindow(excludeHwnd, mode == ScreenshotCaptureMode.ActiveBrowserContent, out var targetTitle);

        switch (backend)
        {
            case ScreenshotBackendKind.CdpBrowserScreenshot:
                return await _cdpService.CapturePageScreenshotAsync(
                    _settingsService.Current.Capture.CdpRemoteDebuggingPort,
                    targetTitle,
                    fullPage: false,
                    cancellationToken).ConfigureAwait(false);

            case ScreenshotBackendKind.ChromeExtensionScreenshot:
                return _extensionBridge.ReadLatestScreenshotCapture();

            case ScreenshotBackendKind.WindowsGraphicsCapture:
                if (targetHwnd == nint.Zero)
                {
                    return Failed(backend, sw, "No active non-overlay target window found for WGC.");
                }
                return Direct3DCaptureBackends.CaptureWithWgc(targetHwnd, targetTitle);

            case ScreenshotBackendKind.DxgiDesktopDuplication:
                if (mode != ScreenshotCaptureMode.SelectedRegion && targetHwnd != nint.Zero && Win32Methods.GetWindowRect(targetHwnd, out var dxRect))
                {
                    regionLeft = dxRect.Left;
                    regionTop = dxRect.Top;
                    regionWidth = Math.Max(1, dxRect.Right - dxRect.Left);
                    regionHeight = Math.Max(1, dxRect.Bottom - dxRect.Top);
                }
                return Direct3DCaptureBackends.CaptureWithDxgi(regionLeft, regionTop, regionWidth, regionHeight);

            case ScreenshotBackendKind.PrintWindow:
                if (targetHwnd == nint.Zero)
                {
                    return Failed(backend, sw, "No target window found for PrintWindow.");
                }
                var pwRes = _gdiService.CaptureRegionOrWindow(CaptureMethod.PrintWindow, targetHwnd, 0, 0, 0, 0, DisplayAffinityMode.None);
                return WrapLegacyResult(backend, pwRes, targetTitle, sw);

            case ScreenshotBackendKind.GdiBitBlt:
            default:
                if (mode == ScreenshotCaptureMode.SelectedRegion && regionWidth > 0 && regionHeight > 0)
                {
                    var regRes = _gdiService.CaptureRegionOrWindow(CaptureMethod.DesktopBitBlt, nint.Zero, regionLeft, regionTop, regionWidth, regionHeight, DisplayAffinityMode.None);
                    return WrapLegacyResult(backend, regRes, $"Region {regionWidth}x{regionHeight}", sw);
                }
                if (mode == ScreenshotCaptureMode.ActiveBrowserContent)
                {
                    var brRes = _gdiService.CaptureActiveBrowserContent(excludeHwnd);
                    return WrapLegacyResult(backend, brRes, targetTitle, sw);
                }
                if (mode == ScreenshotCaptureMode.ActiveWindow && targetHwnd != nint.Zero && Win32Methods.GetWindowRect(targetHwnd, out var wRect))
                {
                    var winRes = _gdiService.CaptureRegionOrWindow(CaptureMethod.DesktopBitBlt, targetHwnd,
                        wRect.Left, wRect.Top, Math.Max(1, wRect.Right - wRect.Left), Math.Max(1, wRect.Bottom - wRect.Top),
                        DisplayAffinityMode.None);
                    return WrapLegacyResult(backend, winRes, targetTitle, sw);
                }
                var fullRes = _gdiService.CaptureRegionOrWindow(CaptureMethod.DesktopBitBlt, nint.Zero, 0, 0,
                    (int)System.Windows.SystemParameters.PrimaryScreenWidth,
                    (int)System.Windows.SystemParameters.PrimaryScreenHeight,
                    DisplayAffinityMode.None);
                return WrapLegacyResult(backend, fullRes, "Primary Display", sw);
        }
    }

    private static ScreenshotBackendResult WrapLegacyResult(
        ScreenshotBackendKind backend,
        CaptureTestResult legacy,
        string targetTitle,
        Stopwatch sw)
    {
        if (!legacy.CaptureSucceeded || legacy.ImagePng is null)
        {
            return Failed(backend, sw, legacy.Notes);
        }

        var analysis = ImageContentValidator.AnalyzePng(legacy.ImagePng);
        return new ScreenshotBackendResult
        {
            Backend = backend,
            Success = !analysis.IsLikelyBlackOrBlank,
            TargetTitle = targetTitle,
            Width = legacy.ImageWidth,
            Height = legacy.ImageHeight,
            DurationMs = sw.ElapsedMilliseconds,
            ImagePng = legacy.ImagePng,
            ImageAnalysis = analysis,
            ErrorMessage = analysis.IsLikelyBlackOrBlank ? $"{backend}: {analysis.Summary}" : null,
            Notes = analysis.Summary
        };
    }

    private static ScreenshotBackendResult Failed(ScreenshotBackendKind kind, Stopwatch sw, string error) => new()
    {
        Backend = kind,
        Success = false,
        DurationMs = sw.ElapsedMilliseconds,
        ErrorMessage = error,
        Notes = error
    };

    private static nint FindTargetWindow(nint excludeHwnd, bool browsersOnly, out string windowTitle)
    {
        windowTitle = string.Empty;
        nint current = Win32Methods.GetTopWindow(nint.Zero);
        int guard = 0;

        while (current != nint.Zero && guard++ < 200)
        {
            if (current != excludeHwnd && Win32Methods.IsWindowVisible(current) && !Win32Methods.IsIconic(current))
            {
                var sb = new System.Text.StringBuilder(256);
                if (Win32Methods.GetWindowText(current, sb, sb.Capacity) > 0)
                {
                    var title = sb.ToString();
                    if (!title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!browsersOnly || IsBrowser(current))
                        {
                            windowTitle = title;
                            return current;
                        }
                    }
                }
            }
            current = Win32Methods.GetWindow(current, Win32Methods.GW_HWNDNEXT);
        }

        return nint.Zero;
    }

    private static bool IsBrowser(nint hwnd)
    {
        try
        {
            _ = Win32Methods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return false;
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName.Equals("chrome", StringComparison.OrdinalIgnoreCase)
                || p.ProcessName.Equals("msedge", StringComparison.OrdinalIgnoreCase)
                || p.ProcessName.Equals("brave", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
