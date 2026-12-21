using System.IO;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Windows.Services;

namespace WindowsVisibilityResearchLab.Windows.Tests;

public sealed class NativeServicesTests
{
    [Fact]
    public void WindowBehaviorService_ZeroHandle_ReturnsErrorSnapshot()
    {
        var service = new WindowBehaviorService();
        var snap = service.GetSnapshot(nint.Zero);

        Assert.Equal(nint.Zero, snap.WindowHandle);
        Assert.NotEqual(0, snap.LastWin32Error);
        Assert.False(string.IsNullOrWhiteSpace(snap.ErrorMessage));
    }

    [Fact]
    public void ScreenCaptureService_ReportsSupportedMethodsAccurately()
    {
        var service = new ScreenCaptureService();

        Assert.True(service.IsMethodSupported(CaptureMethod.DesktopBitBlt, out _));
        Assert.True(service.IsMethodSupported(CaptureMethod.PrintWindow, out _));
        Assert.True(service.IsMethodSupported(CaptureMethod.ApplicationScreenshot, out _));
        Assert.False(service.IsMethodSupported(CaptureMethod.WindowsGraphicsCapture, out var reason));
        Assert.Contains("Not implemented", reason);
    }

    [Fact]
    public void HotkeyGestureParser_ParsesValidAndRejectsInvalid()
    {
        Assert.True(HotkeyGestureParser.TryParse("Ctrl+Alt+Space", out var mods, out var vk, out _));
        Assert.NotEqual(0u, mods);
        Assert.NotEqual(0u, vk);

        Assert.False(HotkeyGestureParser.TryParse("", out _, out _, out var err1));
        Assert.False(string.IsNullOrWhiteSpace(err1));

        Assert.False(HotkeyGestureParser.TryParse("Ctrl+NonExistentKeyXYZ", out _, out _, out var err2));
        Assert.False(string.IsNullOrWhiteSpace(err2));
    }

    [Fact]
    public void HotkeyBackends_UnregisterAll_ClearsRegistrationsSafely()
    {
        var regBackend = new RegisterHotKeyBackend();
        var rawBackend = new RawInputHotkeyBackend();

        var badRaw = rawBackend.Register(1, "Ctrl+Alt+Space", nint.Zero);
        Assert.False(badRaw.IsRegistered);

        regBackend.UnregisterAll(nint.Zero);
        rawBackend.UnregisterAll(nint.Zero);

        Assert.Empty(regBackend.GetRegistrations());
        Assert.Empty(rawBackend.GetRegistrations());
    }

    [Fact]
    public void ProcessInspector_InspectsSystem32RuntimeBroker()
    {
        var inspector = new ProcessInspectorService();
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "RuntimeBroker.exe");
        var meta = inspector.InspectFile(path);

        Assert.NotNull(meta);
        Assert.Equal("RuntimeBroker", meta!.ProcessName);
        Assert.True(meta.FileSizeBytes > 0);
        Assert.False(string.IsNullOrWhiteSpace(meta.Sha256Hash));
    }

    [Fact]
    public void TextCaptureService_IsMeaningfulContent_RejectsShellAndTitleOnly()
    {
        Assert.False(TextCaptureService.IsMeaningfulContent("Chrome Legacy Window", "Codetantra - Chrome"));
        Assert.False(TextCaptureService.IsMeaningfulContent("Codetantra - Chrome", "Codetantra - Chrome"));
        Assert.False(TextCaptureService.IsMeaningfulContent("short", "Title"));
        Assert.True(TextCaptureService.IsMeaningfulContent("Given an array of integers nums and an integer target, return indices.", "Codetantra - Chrome"));
    }

    [Fact]
    public void ScreenCaptureService_RegionBoundsMatchRequestedDimensions()
    {
        var service = new ScreenCaptureService();
        var res = service.CaptureRegionOrWindow(
            CaptureMethod.DesktopBitBlt,
            nint.Zero,
            0, 0, 120, 80,
            DisplayAffinityMode.None);

        Assert.True(res.CaptureSucceeded);
        Assert.Equal(120, res.ImageWidth);
        Assert.Equal(80, res.ImageHeight);
        Assert.NotNull(res.ImagePng);
        Assert.NotEmpty(res.ImagePng!);
    }

    [Fact]
    public void HotkeyGestureParser_ParsesAllDefaultOverlayShortcuts()
    {
        string[] gestures =
        [
            "Ctrl+Alt+Space",
            "Ctrl+Shift+E",
            "Ctrl+Shift+C",
            "Ctrl+Shift+S",
            "Ctrl+Shift+Z"
        ];

        foreach (var g in gestures)
        {
            Assert.True(HotkeyGestureParser.TryParse(g, out var mods, out var vk, out _), $"Failed to parse '{g}'");
            Assert.NotEqual(0u, mods);
            Assert.NotEqual(0u, vk);
        }
    }

    [Fact]
    public void CdpClientService_ParsesAndMatchesBestPageTarget()
    {
        const string json = """
            [
              { "id": "1", "type": "page", "title": "DevTools", "url": "devtools://devtools/bundled/inspector.html", "webSocketDebuggerUrl": "ws://127.0.0.1:9222/devtools/page/1" },
              { "id": "2", "type": "page", "title": "Two Sum - Practice", "url": "https://example.edu/practice/two-sum", "webSocketDebuggerUrl": "ws://127.0.0.1:9222/devtools/page/2" }
            ]
            """;

        var targets = CdpClientService.ParseTargets(json);
        var matched = CdpClientService.MatchBestPageTarget(targets, "Two Sum - Practice - Google Chrome");

        Assert.NotNull(matched);
        Assert.Equal("2", matched!.Id);
        Assert.Equal("https://example.edu/practice/two-sum", matched.Url);
    }

    [Fact]
    public void CdpClientService_ParsesStructuredDomAndEditorPayload()
    {
        const string payload = """
            {
              "title": "Two Sum",
              "url": "https://example.edu/two-sum",
              "headings": "Two Sum Problem",
              "content": "Given an array of integers nums and target, return indices.",
              "editorCode": "def twoSum(nums, target):\n    pass",
              "editorKind": "Monaco",
              "editorDetected": true,
              "editorPartial": false,
              "inaccessibleFrames": 0
            }
            """;

        var diag = new Core.Models.CaptureDiagnostics();
        var res = CdpClientService.ParseDomExtractionPayload(payload, "Two Sum", "", diag, 15);

        Assert.True(res.Success);
        Assert.Equal(Core.Models.TextCaptureSource.BrowserDom, res.SourceUsed);
        Assert.True(diag.EditorDetected);
        Assert.Contains("Monaco", res.Text);
        Assert.Contains("def twoSum", res.Text);
    }

    [Fact]
    public void ImageContentValidator_DistinguishesDeadBlackFrameFromDarkUi()
    {
        // 1. Dead black frame (all zeros)
        byte[] black = new byte[40 * 40 * 4];
        for (int i = 3; i < black.Length; i += 4) black[i] = 255;
        var blackAnalysis = ImageContentValidator.AnalyzeBgraPixels(black, 40, 40);
        Assert.True(blackAnalysis.IsLikelyBlackOrBlank);

        // 2. Dark UI (#000000 background with bright text pixels)
        byte[] darkUi = new byte[40 * 40 * 4];
        for (int i = 3; i < darkUi.Length; i += 4) darkUi[i] = 255;
        for (int i = 0; i < darkUi.Length / 10; i += 4)
        {
            darkUi[i] = 245;
            darkUi[i + 1] = 245;
            darkUi[i + 2] = 245;
        }
        var darkUiAnalysis = ImageContentValidator.AnalyzeBgraPixels(darkUi, 40, 40);
        Assert.False(darkUiAnalysis.IsLikelyBlackOrBlank);
    }

    [Fact]
    public void MsaaTextCaptureBackend_ZeroHandle_FailsGracefully()
    {
        var res = MsaaTextCaptureBackend.Extract(nint.Zero, "Test", "chrome");
        Assert.False(res.Success);
        Assert.False(string.IsNullOrWhiteSpace(res.SourceDescription));
    }
}
