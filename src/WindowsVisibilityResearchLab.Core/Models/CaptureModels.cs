namespace WindowsVisibilityResearchLab.Core.Models;

public enum TextCaptureSource
{
    None,
    BrowserDom,
    UiAutomation,
    Ocr,
    Clipboard,
    WindowTitleOnly
}

public enum ScreenshotCaptureMode
{
    SelectedRegion,
    ActiveWindow,
    ActiveBrowserContent,
    FullDesktop
}

public sealed class CaptureDiagnostics
{
    public string ActiveProcessName { get; set; } = string.Empty;
    public string ActiveWindowTitle { get; set; } = string.Empty;
    public bool IsBrowserDetected { get; set; }
    public bool CdpAvailable { get; set; }
    public string UiaResultSummary { get; set; } = "Not run";
    public bool OcrAttempted { get; set; }
    public bool EditorDetected { get; set; }
    public bool EditorExtractionPartial { get; set; }
    public int ExtractedCharCount { get; set; }
    public TextCaptureSource SourceUsed { get; set; } = TextCaptureSource.None;
    public string FailureReason { get; set; } = string.Empty;
    public bool IsTitleOnlyWarning { get; set; }
}

public sealed class TextCaptureResult
{
    public bool Success { get; init; }
    public string Text { get; init; } = string.Empty;
    public string PageTitle { get; init; } = string.Empty;
    public TextCaptureSource SourceUsed { get; init; } = TextCaptureSource.None;
    public string SourceDescription { get; init; } = string.Empty;
    public CaptureDiagnostics Diagnostics { get; init; } = new();
}
