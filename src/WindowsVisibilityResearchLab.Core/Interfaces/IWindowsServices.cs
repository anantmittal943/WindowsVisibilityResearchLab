using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Core.Interfaces;

public interface IEnvironmentInfoService
{
    EnvironmentSnapshot GetSnapshot(string applicationVersion);
    IReadOnlyList<MonitorInfoDto> GetMonitors();
}

public interface IWindowBehaviorService
{
    WindowStyleSnapshot GetSnapshot(nint hwnd);
    WindowStyleSnapshot ApplyExtendedStyle(nint hwnd, uint exStyleFlag, bool enable);
    WindowStyleSnapshot SetTopmost(nint hwnd, bool topmost);
    WindowStyleSnapshot SetDisplayAffinity(nint hwnd, DisplayAffinityMode affinity);
    WindowStyleSnapshot ResetToNormal(nint hwnd);
}

public interface IScreenCaptureService
{
    bool IsMethodSupported(CaptureMethod method, out string reason);
    CaptureTestResult CaptureRegionOrWindow(
        CaptureMethod method,
        nint targetHwnd,
        int left,
        int top,
        int width,
        int height,
        DisplayAffinityMode appliedAffinity);

    CaptureTestResult CaptureActiveWindow(nint excludeHwnd);
    CaptureTestResult CaptureActiveBrowserContent(nint excludeHwnd);
}

public interface IHotkeyBackend
{
    HotkeyBackendType BackendType { get; }
    event EventHandler<HotkeyEventDto>? HotkeyTriggered;

    HotkeyRegistrationStatus Register(int id, string gesture, nint targetHwnd);
    bool Unregister(int id, nint targetHwnd);
    void UnregisterAll(nint targetHwnd);
    IReadOnlyList<HotkeyRegistrationStatus> GetRegistrations();
}

public interface IProcessInspectorService
{
    IReadOnlyList<ProcessMetadataDto> ListProcesses(int maxCount = 200);
    ProcessMetadataDto? InspectProcessById(int pid);
    ProcessMetadataDto? InspectFile(string executablePath);
}

public interface ISecurityObservabilityService
{
    SecurityObservabilityDto CollectSnapshot(string appInstallDirectory);
}

public interface IPackagingInspectorService
{
    Task<IReadOnlyList<PackagingProfileResult>> RunPackagingComparisonAsync(
        string workingDirectory,
        CancellationToken cancellationToken = default);
}
