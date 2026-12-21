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
}
