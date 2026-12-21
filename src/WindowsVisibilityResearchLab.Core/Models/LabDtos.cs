using WindowsVisibilityResearchLab.Core.Enums;

namespace WindowsVisibilityResearchLab.Core.Models;

public sealed class MonitorInfoDto
{
    public int Index { get; init; }
    public string DeviceName { get; init; } = string.Empty;
    public bool IsPrimary { get; init; }
    public int Left { get; init; }
    public int Top { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public uint DpiX { get; init; }
    public uint DpiY { get; init; }
    public double ScaleFactor => DpiX / 96.0;
}

public sealed class WindowStyleSnapshot
{
    public nint WindowHandle { get; init; }
    public uint StyleFlags { get; init; }
    public uint ExtendedStyleFlags { get; init; }
    public bool IsTopmost { get; init; }
    public bool IsToolWindow { get; init; }
    public bool IsNoActivate { get; init; }
    public bool IsLayered { get; init; }
    public bool IsVisible { get; init; }
    public DisplayAffinityMode DisplayAffinity { get; init; }
    public int LastWin32Error { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class CaptureTestResult
{
    public CaptureMethod Method { get; init; }
    public DisplayAffinityMode AppliedAffinity { get; init; }
    public bool AffinitySucceeded { get; init; }
    public int AffinityWin32Error { get; init; }
    public bool CaptureSucceeded { get; init; }
    public int CaptureWin32Error { get; init; }
    public bool IsSupported { get; init; } = true;
    public string ExpectedVisibility { get; init; } = string.Empty;
    public string ObservedVisibility { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public byte[]? ImagePng { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
}

public sealed class HotkeyRegistrationStatus
{
    public int Id { get; init; }
    public string Gesture { get; init; } = string.Empty;
    public HotkeyBackendType Backend { get; init; }
    public bool IsRegistered { get; init; }
    public int LastWin32Error { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
}

public sealed class HotkeyEventDto
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public HotkeyBackendType Backend { get; init; }
    public string Gesture { get; init; } = string.Empty;
    public uint VirtualKey { get; init; }
    public string KeyState { get; init; } = string.Empty;
    public string? DeviceName { get; init; }
}

public sealed class ProcessMetadataDto
{
    public int Pid { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public int? ParentPid { get; init; }
    public string? ParentProcessName { get; init; }
    public DateTimeOffset? StartTime { get; init; }
    public long? FileSizeBytes { get; init; }
    public string? FileVersion { get; init; }
    public string? ProductName { get; init; }
    public string? CompanyName { get; init; }
    public string? Publisher { get; init; }
    public string AuthenticodeStatus { get; init; } = "Unknown";
    public string? Sha256Hash { get; init; }
    public string Architecture { get; init; } = string.Empty;
    public List<string> InspectionNotes { get; init; } = new();
}

public sealed class PackagingProfileResult
{
    public string ModeName { get; init; } = string.Empty;
    public string PublishArguments { get; init; } = string.Empty;
    public string OutputPath { get; init; } = string.Empty;
    public long TotalOutputBytes { get; init; }
    public long MainExecutableBytes { get; init; }
    public int FileCount { get; init; }
    public bool RequiresInstalledRuntime { get; init; }
    public string RuntimeVersion { get; init; } = string.Empty;
    public TimeSpan? StartupDuration { get; init; }
    public List<string> ObservedTempFiles { get; init; } = new();
    public List<string> EmbeddedIndicators { get; init; } = new();
    public string Notes { get; init; } = string.Empty;
}

public sealed class SecurityObservabilityDto
{
    public DateTimeOffset CapturedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string ExecutablePath { get; init; } = string.Empty;
    public string DigitalSignatureStatus { get; init; } = string.Empty;
    public string StartupMethod { get; init; } = string.Empty;
    public string InstallDirectory { get; init; } = string.Empty;
    public List<string> ApplicationScheduledTasks { get; init; } = new();
    public string DefenderInspectionStatus { get; init; } = string.Empty;
    public int CurrentPid { get; init; }
    public int? ParentPid { get; init; }
    public List<ObservabilityChecklistItem> Checklist { get; init; } = new();
}

public sealed class ObservabilityChecklistItem
{
    public string Indicator { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string WhySecurityToolsMonitorThis { get; init; } = string.Empty;
}
