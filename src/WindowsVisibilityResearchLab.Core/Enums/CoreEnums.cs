namespace WindowsVisibilityResearchLab.Core.Enums;

public enum ExperimentStatus
{
    Idle,
    Initializing,
    Running,
    Completed,
    Failed,
    Cancelled
}

public enum ExperimentCategory
{
    Overlay,
    ScreenCapture,
    WindowBehavior,
    Hotkeys,
    ProcessMetadata,
    Packaging,
    SecurityObservability
}

public enum LogLevelEntry
{
    Trace,
    Debug,
    Information,
    Warning,
    Error,
    Critical
}

public enum DisplayAffinityMode : uint
{
    None = 0x00000000,
    Monitor = 0x00000001,
    ExcludeFromCapture = 0x00000011
}

public enum CaptureMethod
{
    DesktopBitBlt,
    PrintWindow,
    ApplicationScreenshot,
    WindowsGraphicsCapture
}

public enum HotkeyBackendType
{
    RegisterHotKey,
    RawInput
}
