using WindowsVisibilityResearchLab.Core.Enums;

namespace WindowsVisibilityResearchLab.Core.Models;

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 4;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Theme { get; set; } = "Dark";
    public OverlaySettings Overlay { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public CaptureSettings Capture { get; set; } = new();
    public LoggingSettings Logging { get; set; } = new();
    public ProviderSettings Providers { get; set; } = new();
}

public sealed class OverlaySettings
{
    public double Opacity { get; set; } = 0.95;
    public double Width { get; set; } = 520;
    public double Height { get; set; } = 640;
    public double Left { get; set; } = 80;
    public double Top { get; set; } = 80;
    public bool Topmost { get; set; } = true;
    public bool NonActivating { get; set; } = false;
    public bool ShowResizeHandles { get; set; } = true;
    public bool StartVisible { get; set; } = true;
    public int TargetMonitorIndex { get; set; } = 0;
}

public sealed class HotkeySettings
{
    public HotkeyBackendType PreferredBackend { get; set; } = HotkeyBackendType.RegisterHotKey;
    public string ToggleOverlayShortcut { get; set; } = "Ctrl+Alt+Space";
    public string ToggleCompactModeShortcut { get; set; } = "Ctrl+Shift+E";
    public string RunCaptureShortcut { get; set; } = "Ctrl+Shift+C";
    public string CaptureScreenshotShortcut { get; set; } = "Ctrl+Shift+S";
    public string ClearContextShortcut { get; set; } = "Ctrl+Shift+Z";
    public bool EnableRawInputResearch { get; set; } = false;
}

public sealed class CaptureSettings
{
    public DisplayAffinityMode DefaultAffinity { get; set; } = DisplayAffinityMode.None;
    public CaptureMethod PreferredCaptureMethod { get; set; } = CaptureMethod.DesktopBitBlt;
    public TextCaptureBackendKind PreferredTextBackend { get; set; } = TextCaptureBackendKind.Automatic;
    public ScreenshotBackendKind PreferredScreenshotBackend { get; set; } = ScreenshotBackendKind.Automatic;
    public ScreenshotCaptureMode PreferredScreenshotMode { get; set; } = ScreenshotCaptureMode.SelectedRegion;
    public int CdpRemoteDebuggingPort { get; set; } = 9222;
    public bool AutoSubmitOnCapture { get; set; } = false;
    public bool AutoSaveCaptureArtifacts { get; set; } = false;
}

public sealed class LoggingSettings
{
    public LogLevelEntry MinimumLevel { get; set; } = LogLevelEntry.Information;
    public int MaxInMemoryEntries { get; set; } = 2000;
    public bool PersistToFile { get; set; } = true;
}

public sealed class ProviderSettings
{
    public string ActiveProvider { get; set; } = "OpenRouter";
    public bool EphemeralModeDefault { get; set; } = false;
    public List<string> ConfiguredProviders { get; set; } = ["OpenRouter", "NVIDIA", "Groq", "Gemini"];
    public Dictionary<string, ProviderProfileSettings> Profiles { get; set; } = CreateDefaultProfiles();

    public static Dictionary<string, ProviderProfileSettings> CreateDefaultProfiles() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["OpenRouter"] = new ProviderProfileSettings
        {
            ProviderId = "OpenRouter",
            BaseUrl = "https://openrouter.ai/api/v1",
            ModelId = "openai/gpt-4o-mini",
            AvailableModels = ["openai/gpt-4o-mini", "anthropic/claude-3.5-sonnet", "google/gemini-2.5-flash"],
            AppTitle = "Windows Visibility Research Lab"
        },
        ["NVIDIA"] = new ProviderProfileSettings
        {
            ProviderId = "NVIDIA",
            BaseUrl = "https://integrate.api.nvidia.com/v1",
            ModelId = "meta/llama-3.1-70b-instruct",
            AvailableModels = ["meta/llama-3.1-70b-instruct", "mistralai/mixtral-8x22b-instruct-v0.1", "nvidia/llama-3.1-nemotron-70b-instruct"]
        },
        ["Groq"] = new ProviderProfileSettings
        {
            ProviderId = "Groq",
            BaseUrl = "https://api.groq.com/openai/v1",
            ModelId = "llama-3.3-70b-versatile",
            AvailableModels = ["llama-3.3-70b-versatile", "llama-3.1-8b-instant", "mixtral-8x7b-32768"]
        },
        ["Gemini"] = new ProviderProfileSettings
        {
            ProviderId = "Gemini",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta",
            ModelId = "gemini-2.5-flash",
            AvailableModels = ["gemini-2.5-flash", "gemini-2.5-pro", "gemini-2.0-flash"]
        }
    };

    public ProviderProfileSettings GetOrCreateProfile(string providerId)
    {
        if (Profiles.TryGetValue(providerId, out var existing))
        {
            return existing;
        }

        var defaults = CreateDefaultProfiles();
        var created = defaults.TryGetValue(providerId, out var def)
            ? def
            : new ProviderProfileSettings { ProviderId = providerId };
        Profiles[providerId] = created;
        return created;
    }
}
