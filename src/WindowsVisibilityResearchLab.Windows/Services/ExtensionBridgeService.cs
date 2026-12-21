using System.IO;
using System.Text.Json;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class ExtensionBridgeService
{
    public string BridgeDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WindowsVisibilityResearchLab",
        "ExtensionBridge");

    public string LatestCapturePath => Path.Combine(BridgeDirectory, "latest_capture.json");

    public TextCaptureResult ReadLatestTextCapture()
    {
        var diag = new CaptureDiagnostics { IsBrowserDetected = true };
        if (!File.Exists(LatestCapturePath))
        {
            diag.FailureReason = "No Chrome Extension capture found. Install the extension from 'extension/' and click Capture in Chrome.";
            return new TextCaptureResult
            {
                Success = false,
                SourceUsed = TextCaptureSource.None,
                SourceDescription = diag.FailureReason,
                Diagnostics = diag
            };
        }

        try
        {
            var json = File.ReadAllText(LatestCapturePath);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var title = root.TryGetProperty("title", out var t) ? t.GetString() ?? string.Empty : string.Empty;
            var url = root.TryGetProperty("url", out var u) ? u.GetString() ?? string.Empty : string.Empty;
            var text = root.TryGetProperty("text", out var tx) ? tx.GetString() ?? string.Empty : string.Empty;

            diag.PageTitle = title;
            diag.PageUrl = url;
            diag.ExtractedCharCount = text.Length;

            if (string.IsNullOrWhiteSpace(text))
            {
                diag.FailureReason = "Extension payload contained empty text.";
                return new TextCaptureResult { Success = false, PageTitle = title, PageUrl = url, Diagnostics = diag };
            }

            diag.SourceUsed = TextCaptureSource.ChromeExtension;
            return new TextCaptureResult
            {
                Success = true,
                Text = text,
                PageTitle = title,
                PageUrl = url,
                SourceUsed = TextCaptureSource.ChromeExtension,
                SourceDescription = $"Chrome Extension ({title})",
                Diagnostics = diag
            };
        }
        catch (Exception ex)
        {
            diag.FailureReason = $"Failed to read extension capture: {ex.Message}";
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }
    }

    public ScreenshotBackendResult ReadLatestScreenshotCapture()
    {
        if (!File.Exists(LatestCapturePath))
        {
            return new ScreenshotBackendResult
            {
                Backend = ScreenshotBackendKind.ChromeExtensionScreenshot,
                Success = false,
                ErrorMessage = "No Chrome Extension screenshot found. Install the extension from 'extension/' and click Capture in Chrome."
            };
        }

        try
        {
            var json = File.ReadAllText(LatestCapturePath);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var title = root.TryGetProperty("title", out var t) ? t.GetString() ?? string.Empty : string.Empty;
            var dataUrl = root.TryGetProperty("screenshotDataUrl", out var s) ? s.GetString() : null;

            if (string.IsNullOrWhiteSpace(dataUrl))
            {
                return new ScreenshotBackendResult
                {
                    Backend = ScreenshotBackendKind.ChromeExtensionScreenshot,
                    Success = false,
                    TargetTitle = title,
                    ErrorMessage = "Extension payload did not include a screenshot."
                };
            }

            var commaIdx = dataUrl.IndexOf(',');
            var base64 = commaIdx >= 0 ? dataUrl[(commaIdx + 1)..] : dataUrl;
            var png = Convert.FromBase64String(base64);
            var analysis = ImageContentValidator.AnalyzePng(png);

            return new ScreenshotBackendResult
            {
                Backend = ScreenshotBackendKind.ChromeExtensionScreenshot,
                Success = !analysis.IsLikelyBlackOrBlank,
                TargetTitle = title,
                Width = analysis.Width,
                Height = analysis.Height,
                ImagePng = png,
                ImageAnalysis = analysis,
                ErrorMessage = analysis.IsLikelyBlackOrBlank ? analysis.Summary : null,
                Notes = $"Captured via Chrome Extension ({title})"
            };
        }
        catch (Exception ex)
        {
            return new ScreenshotBackendResult
            {
                Backend = ScreenshotBackendKind.ChromeExtensionScreenshot,
                Success = false,
                ErrorMessage = $"Extension screenshot read error: {ex.Message}"
            };
        }
    }
}
