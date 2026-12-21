namespace WindowsVisibilityResearchLab.Core.Models;

public enum TextCaptureSource
{
    None,
    BrowserDom,
    ChromeExtension,
    UiAutomation,
    Msaa,
    Ocr,
    TesseractOcr,
    PaddleOcr,
    Clipboard,
    WindowTitleOnly
}

public enum TextCaptureBackendKind
{
    Automatic,
    Cdp,
    ChromeExtension,
    UiAutomation,
    Msaa,
    WindowsOcr,
    TesseractOcr,
    PaddleOcr,
    Clipboard
}

public enum ScreenshotCaptureMode
{
    SelectedRegion,
    ActiveWindow,
    ActiveBrowserContent,
    FullDesktop
}

public enum ScreenshotBackendKind
{
    Automatic,
    WindowsGraphicsCapture,
    DxgiDesktopDuplication,
    PrintWindow,
    GdiBitBlt,
    CdpBrowserScreenshot,
    ChromeExtensionScreenshot
}

public sealed class BlackImageAnalysis
{
    public int Width { get; init; }
    public int Height { get; init; }
    public double NearBlackRatio { get; init; }
    public double TransparentRatio { get; init; }
    public double LuminanceStdDev { get; init; }
    public bool IsLikelyBlackOrBlank { get; init; }
    public string Summary { get; init; } = string.Empty;
}

public sealed class CaptureDiagnostics
{
    public string ActiveProcessName { get; set; } = string.Empty;
    public string ActiveWindowTitle { get; set; } = string.Empty;
    public string PageUrl { get; set; } = string.Empty;
    public string PageTitle { get; set; } = string.Empty;
    public bool IsBrowserDetected { get; set; }
    public bool CdpAvailable { get; set; }
    public string UiaResultSummary { get; set; } = "Not run";
    public bool OcrAttempted { get; set; }
    public bool EditorDetected { get; set; }
    public bool EditorExtractionPartial { get; set; }
    public int ExtractedCharCount { get; set; }
    public long DurationMs { get; set; }
    public TextCaptureSource SourceUsed { get; set; } = TextCaptureSource.None;
    public string FailureReason { get; set; } = string.Empty;
    public bool IsTitleOnlyWarning { get; set; }
}

public sealed class TextCaptureResult
{
    public bool Success { get; init; }
    public bool IsPartial { get; init; }
    public string Text { get; init; } = string.Empty;
    public string PageTitle { get; init; } = string.Empty;
    public string PageUrl { get; init; } = string.Empty;
    public TextCaptureSource SourceUsed { get; init; } = TextCaptureSource.None;
    public string SourceDescription { get; init; } = string.Empty;
    public CaptureDiagnostics Diagnostics { get; init; } = new();
}

public sealed class ScreenshotBackendResult
{
    public ScreenshotBackendKind Backend { get; init; }
    public bool Success { get; init; }
    public string TargetTitle { get; init; } = string.Empty;
    public int Width { get; init; }
    public int Height { get; init; }
    public long DurationMs { get; init; }
    public byte[]? ImagePng { get; init; }
    public BlackImageAnalysis? ImageAnalysis { get; init; }
    public string? ErrorMessage { get; init; }
    public string Notes { get; init; } = string.Empty;
}

public sealed class CaptureAttemptReport
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public string Method { get; init; } = string.Empty;
    public string Browser { get; init; } = "Unknown";
    public string ActiveProcess { get; init; } = string.Empty;
    public string ActiveWindow { get; init; } = string.Empty;
    public string PageUrl { get; init; } = string.Empty;
    public string PageTitle { get; init; } = string.Empty;
    public int ExtractedCharacters { get; init; }
    public string ScreenshotDimensions { get; init; } = "-";
    public long DurationMs { get; init; }
    public string Result { get; init; } = "Failed";
    public string Error { get; init; } = string.Empty;
    public string? TextPreview { get; init; }
    public byte[]? ImagePng { get; init; }
}
