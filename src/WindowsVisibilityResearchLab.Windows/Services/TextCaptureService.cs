using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Windows.Native;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class TextCaptureService : ITextCaptureService
{
    private static readonly HashSet<string> BrowserProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "vivaldi", "opera"
    };

    private static readonly HashSet<string> IgnoredShellLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "Chrome Legacy Window",
        "Intermediate D3D Window",
        "Address and search bar",
        "Back",
        "Forward",
        "Reload",
        "Minimize",
        "Maximize",
        "Restore",
        "Close",
        "New Tab"
    };

    private readonly IScreenCaptureService _screenCaptureService;
    private readonly ISettingsService _settingsService;
    private readonly ICdpService _cdpService;
    private readonly ExtensionBridgeService _extensionBridge;

    public TextCaptureService(
        IScreenCaptureService screenCaptureService,
        ISettingsService settingsService,
        ICdpService cdpService,
        ExtensionBridgeService extensionBridge)
    {
        _screenCaptureService = screenCaptureService;
        _settingsService = settingsService;
        _cdpService = cdpService;
        _extensionBridge = extensionBridge;
    }

    public static bool IsIgnoredShellLabel(string label) => IgnoredShellLabels.Contains(label);

    public async Task<(bool Success, string Text, string SourceDescription)> CaptureForegroundTextAsync(
        nint excludeHwnd = 0,
        CancellationToken cancellationToken = default)
    {
        var res = await CaptureAsync(excludeHwnd, null, TextCaptureBackendKind.Automatic, cancellationToken).ConfigureAwait(false);
        return (res.Success, res.Text, res.SourceDescription);
    }

    public async Task<TextCaptureResult> CaptureAsync(
        nint excludeHwnd = 0,
        byte[]? regionImagePngForOcr = null,
        TextCaptureBackendKind preferredBackend = TextCaptureBackendKind.Automatic,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();

        if (regionImagePngForOcr is { Length: > 0 })
        {
            var (ocrOk, ocrText, ocrErr) = await RunOcrOnPngAsync(regionImagePngForOcr, cancellationToken).ConfigureAwait(false);
            var ocrDiag = new CaptureDiagnostics
            {
                OcrAttempted = true,
                ExtractedCharCount = ocrText.Length,
                DurationMs = sw.ElapsedMilliseconds,
                SourceUsed = ocrOk ? TextCaptureSource.Ocr : TextCaptureSource.None,
                FailureReason = ocrErr ?? string.Empty,
                EditorDetected = LooksLikeCode(ocrText),
                EditorExtractionPartial = LooksLikeCode(ocrText)
            };

            return new TextCaptureResult
            {
                Success = ocrOk,
                IsPartial = ocrDiag.EditorExtractionPartial,
                Text = ocrText,
                SourceUsed = ocrDiag.SourceUsed,
                SourceDescription = ocrOk ? "Selected Region Windows OCR" : (ocrErr ?? "OCR failed."),
                Diagnostics = ocrDiag
            };
        }

        var (targetHwnd, windowTitle, processName) = FindTargetWindow(excludeHwnd);
        bool isBrowser = BrowserProcessNames.Contains(processName);
        int cdpPort = _settingsService.Current.Capture.CdpRemoteDebuggingPort;

        if (preferredBackend != TextCaptureBackendKind.Automatic)
        {
            return await ExecuteSingleBackendAsync(preferredBackend, targetHwnd, windowTitle, processName, isBrowser, cdpPort, sw, cancellationToken)
                .ConfigureAwait(false);
        }

        // Automatic fallback pipeline: CDP -> Chrome Extension -> UIA -> MSAA -> Windows OCR
        var combinedDiag = new CaptureDiagnostics
        {
            ActiveWindowTitle = windowTitle,
            ActiveProcessName = processName,
            IsBrowserDetected = isBrowser
        };

        if (isBrowser)
        {
            var cdpRes = await _cdpService.ExtractActivePageAsync(cdpPort, windowTitle, cancellationToken).ConfigureAwait(false);
            combinedDiag.CdpAvailable = cdpRes.Diagnostics.CdpAvailable;
            if (cdpRes.Success)
            {
                cdpRes.Diagnostics.ActiveProcessName = processName;
                return cdpRes;
            }

            var extRes = _extensionBridge.ReadLatestTextCapture();
            if (extRes.Success)
            {
                extRes.Diagnostics.ActiveProcessName = processName;
                return extRes;
            }
        }

        var uiaRes = await RunUiaBackendAsync(targetHwnd, windowTitle, processName, cancellationToken).ConfigureAwait(false);
        combinedDiag.UiaResultSummary = uiaRes.Diagnostics.UiaResultSummary;
        combinedDiag.EditorDetected |= uiaRes.Diagnostics.EditorDetected;
        if (uiaRes.Success)
        {
            uiaRes.Diagnostics.CdpAvailable = combinedDiag.CdpAvailable;
            return uiaRes;
        }

        var msaaRes = await Task.Run(() => MsaaTextCaptureBackend.Extract(targetHwnd, windowTitle, processName), cancellationToken)
            .ConfigureAwait(false);
        if (msaaRes.Success)
        {
            msaaRes.Diagnostics.CdpAvailable = combinedDiag.CdpAvailable;
            msaaRes.Diagnostics.UiaResultSummary = combinedDiag.UiaResultSummary;
            return msaaRes;
        }

        var ocrWindowRes = await RunActiveWindowOcrAsync(targetHwnd, windowTitle, processName, cancellationToken).ConfigureAwait(false);
        combinedDiag.OcrAttempted = true;
        if (ocrWindowRes.Success)
        {
            ocrWindowRes.Diagnostics.CdpAvailable = combinedDiag.CdpAvailable;
            ocrWindowRes.Diagnostics.UiaResultSummary = combinedDiag.UiaResultSummary;
            return ocrWindowRes;
        }

        combinedDiag.DurationMs = sw.ElapsedMilliseconds;
        combinedDiag.IsTitleOnlyWarning = !string.IsNullOrWhiteSpace(windowTitle);
        combinedDiag.FailureReason = isBrowser
            ? "CDP unavailable (port " + cdpPort + "), UIA/MSAA saw only browser shell ('" + windowTitle + "'), and window OCR returned no readable text. Launch CDP Chrome or use Selected Region Screenshot."
            : "UIA, MSAA, and active-window OCR returned no readable text.";

        return new TextCaptureResult
        {
            Success = false,
            PageTitle = windowTitle,
            SourceUsed = TextCaptureSource.None,
            SourceDescription = combinedDiag.FailureReason,
            Diagnostics = combinedDiag
        };
    }

    private async Task<TextCaptureResult> ExecuteSingleBackendAsync(
        TextCaptureBackendKind backend,
        nint targetHwnd,
        string windowTitle,
        string processName,
        bool isBrowser,
        int cdpPort,
        Stopwatch sw,
        CancellationToken cancellationToken)
    {
        return backend switch
        {
            TextCaptureBackendKind.Cdp => await _cdpService.ExtractActivePageAsync(cdpPort, windowTitle, cancellationToken).ConfigureAwait(false),
            TextCaptureBackendKind.ChromeExtension => _extensionBridge.ReadLatestTextCapture(),
            TextCaptureBackendKind.UiAutomation => await RunUiaBackendAsync(targetHwnd, windowTitle, processName, cancellationToken).ConfigureAwait(false),
            TextCaptureBackendKind.Msaa => await Task.Run(() => MsaaTextCaptureBackend.Extract(targetHwnd, windowTitle, processName), cancellationToken).ConfigureAwait(false),
            TextCaptureBackendKind.WindowsOcr => await RunActiveWindowOcrAsync(targetHwnd, windowTitle, processName, cancellationToken).ConfigureAwait(false),
            TextCaptureBackendKind.TesseractOcr => await RunExternalCliOcrAsync(targetHwnd, windowTitle, processName, isTesseract: true, sw, cancellationToken).ConfigureAwait(false),
            TextCaptureBackendKind.PaddleOcr => await RunExternalCliOcrAsync(targetHwnd, windowTitle, processName, isTesseract: false, sw, cancellationToken).ConfigureAwait(false),
            TextCaptureBackendKind.Clipboard => await ReadClipboardExplicitAsync(windowTitle, processName, sw).ConfigureAwait(false),
            _ => new TextCaptureResult { Success = false, SourceDescription = "Unsupported backend." }
        };
    }

    private async Task<TextCaptureResult> RunUiaBackendAsync(
        nint targetHwnd,
        string windowTitle,
        string processName,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var diag = new CaptureDiagnostics
        {
            ActiveWindowTitle = windowTitle,
            ActiveProcessName = processName,
            IsBrowserDetected = BrowserProcessNames.Contains(processName)
        };

        if (targetHwnd == nint.Zero)
        {
            diag.UiaResultSummary = "No active non-overlay target window found.";
            diag.FailureReason = diag.UiaResultSummary;
            diag.DurationMs = sw.ElapsedMilliseconds;
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }

        var (uiaText, editorFound) = await Task.Run(
            () => ExtractViaUiAutomation(targetHwnd, windowTitle, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        diag.EditorDetected = editorFound;
        diag.DurationMs = sw.ElapsedMilliseconds;
        diag.ExtractedCharCount = uiaText.Length;

        if (IsMeaningfulContent(uiaText, windowTitle))
        {
            diag.UiaResultSummary = $"Extracted {uiaText.Length} chars via UIA (ControlView + RawView)";
            diag.SourceUsed = TextCaptureSource.UiAutomation;
            return new TextCaptureResult
            {
                Success = true,
                Text = uiaText,
                PageTitle = windowTitle,
                SourceUsed = TextCaptureSource.UiAutomation,
                SourceDescription = $"UI Automation ({processName})",
                Diagnostics = diag
            };
        }

        diag.IsTitleOnlyWarning = !string.IsNullOrWhiteSpace(windowTitle);
        diag.UiaResultSummary = "UIA saw only browser shell / window title ('Chrome Legacy Window' or empty renderer tree).";
        diag.FailureReason = diag.UiaResultSummary;
        return new TextCaptureResult
        {
            Success = false,
            PageTitle = windowTitle,
            SourceUsed = TextCaptureSource.WindowTitleOnly,
            SourceDescription = diag.FailureReason,
            Diagnostics = diag
        };
    }

    private async Task<TextCaptureResult> RunActiveWindowOcrAsync(
        nint targetHwnd,
        string windowTitle,
        string processName,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var diag = new CaptureDiagnostics
        {
            ActiveWindowTitle = windowTitle,
            ActiveProcessName = processName,
            IsBrowserDetected = BrowserProcessNames.Contains(processName),
            OcrAttempted = true
        };

        if (targetHwnd == nint.Zero || !Win32Methods.GetWindowRect(targetHwnd, out var rect))
        {
            diag.FailureReason = "No valid target window bounds for active-window OCR.";
            diag.DurationMs = sw.ElapsedMilliseconds;
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }

        int w = Math.Max(1, rect.Right - rect.Left);
        int h = Math.Max(1, rect.Bottom - rect.Top);

        // Prefer BitBlt screen region of the target window to avoid black GPU PrintWindow frames on Chrome
        var snap = _screenCaptureService.CaptureRegionOrWindow(
            CaptureMethod.DesktopBitBlt,
            targetHwnd,
            rect.Left, rect.Top, w, h,
            DisplayAffinityMode.None);

        if (!snap.CaptureSucceeded || snap.ImagePng is null)
        {
            diag.FailureReason = $"Window capture for OCR failed: {snap.Notes}";
            diag.DurationMs = sw.ElapsedMilliseconds;
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }

        var analysis = ImageContentValidator.AnalyzePng(snap.ImagePng);
        if (analysis.IsLikelyBlackOrBlank)
        {
            diag.FailureReason = $"Captured window image was black/blank ({analysis.Summary}); OCR aborted.";
            diag.DurationMs = sw.ElapsedMilliseconds;
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }

        var (ocrOk, ocrText, ocrErr) = await RunOcrOnPngAsync(snap.ImagePng, cancellationToken).ConfigureAwait(false);
        diag.DurationMs = sw.ElapsedMilliseconds;
        diag.ExtractedCharCount = ocrText.Length;

        if (ocrOk && IsMeaningfulContent(ocrText, windowTitle))
        {
            diag.SourceUsed = TextCaptureSource.Ocr;
            diag.EditorDetected = LooksLikeCode(ocrText);
            diag.EditorExtractionPartial = diag.EditorDetected;
            return new TextCaptureResult
            {
                Success = true,
                IsPartial = diag.EditorExtractionPartial,
                Text = ocrText,
                PageTitle = windowTitle,
                SourceUsed = TextCaptureSource.Ocr,
                SourceDescription = diag.EditorDetected
                    ? $"Windows OCR ({processName}) — code editor text may be partial"
                    : $"Windows OCR ({processName})",
                Diagnostics = diag
            };
        }

        diag.FailureReason = ocrErr ?? "Windows OCR returned no meaningful text.";
        return new TextCaptureResult
        {
            Success = false,
            PageTitle = windowTitle,
            SourceDescription = diag.FailureReason,
            Diagnostics = diag
        };
    }

    private async Task<TextCaptureResult> RunExternalCliOcrAsync(
        nint targetHwnd,
        string windowTitle,
        string processName,
        bool isTesseract,
        Stopwatch sw,
        CancellationToken cancellationToken)
    {
        var diag = new CaptureDiagnostics
        {
            ActiveWindowTitle = windowTitle,
            ActiveProcessName = processName,
            OcrAttempted = true
        };

        string exeName = isTesseract ? "tesseract.exe" : "paddleocr.exe";
        string? exePath = FindOnPath(exeName);
        if (exePath is null && isTesseract)
        {
            var progFiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tesseract-OCR", "tesseract.exe");
            if (File.Exists(progFiles)) exePath = progFiles;
        }

        if (exePath is null)
        {
            diag.DurationMs = sw.ElapsedMilliseconds;
            diag.FailureReason = isTesseract
                ? "Tesseract OCR not installed (tesseract.exe not found in PATH or Program Files\\Tesseract-OCR)."
                : "PaddleOCR CLI not installed (paddleocr.exe not found in PATH). Use Windows OCR instead.";
            return new TextCaptureResult
            {
                Success = false,
                SourceUsed = TextCaptureSource.None,
                SourceDescription = diag.FailureReason,
                Diagnostics = diag
            };
        }

        if (targetHwnd == nint.Zero || !Win32Methods.GetWindowRect(targetHwnd, out var rect))
        {
            diag.FailureReason = "No target window bounds for OCR.";
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }

        var snap = _screenCaptureService.CaptureRegionOrWindow(
            CaptureMethod.DesktopBitBlt,
            targetHwnd,
            rect.Left, rect.Top,
            Math.Max(1, rect.Right - rect.Left),
            Math.Max(1, rect.Bottom - rect.Top),
            DisplayAffinityMode.None);

        if (!snap.CaptureSucceeded || snap.ImagePng is null)
        {
            diag.FailureReason = "Failed to capture window image for external OCR.";
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }

        var tempPng = Path.Combine(Path.GetTempPath(), $"wvrl_ocr_{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllBytesAsync(tempPng, snap.ImagePng, cancellationToken).ConfigureAwait(false);
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = isTesseract ? $"\"{tempPng}\" stdout" : $"--image_dir \"{tempPng}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                diag.FailureReason = $"Failed to launch {exeName}.";
                return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
            }
            var output = await proc.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            diag.DurationMs = sw.ElapsedMilliseconds;

            var trimmed = output.Trim();
            diag.ExtractedCharCount = trimmed.Length;
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                diag.FailureReason = $"{exeName} returned empty text.";
                return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
            }

            diag.SourceUsed = isTesseract ? TextCaptureSource.TesseractOcr : TextCaptureSource.PaddleOcr;
            return new TextCaptureResult
            {
                Success = true,
                Text = trimmed,
                PageTitle = windowTitle,
                SourceUsed = diag.SourceUsed,
                SourceDescription = $"{(isTesseract ? "Tesseract" : "PaddleOCR")} ({processName})",
                Diagnostics = diag
            };
        }
        finally
        {
            if (File.Exists(tempPng)) File.Delete(tempPng);
        }
    }

    private static async Task<TextCaptureResult> ReadClipboardExplicitAsync(
        string windowTitle,
        string processName,
        Stopwatch sw)
    {
        var diag = new CaptureDiagnostics
        {
            ActiveWindowTitle = windowTitle,
            ActiveProcessName = processName
        };

        string? clipboardText = null;
        if (Application.Current?.Dispatcher is not null)
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                if (Clipboard.ContainsText())
                {
                    clipboardText = Clipboard.GetText();
                }
            });
        }

        diag.DurationMs = sw.ElapsedMilliseconds;
        var text = clipboardText?.Trim() ?? string.Empty;
        diag.ExtractedCharCount = text.Length;

        if (string.IsNullOrWhiteSpace(text))
        {
            diag.FailureReason = "Clipboard does not contain text. Copy text with Ctrl+C first, then click Clipboard capture.";
            return new TextCaptureResult { Success = false, SourceDescription = diag.FailureReason, Diagnostics = diag };
        }

        diag.SourceUsed = TextCaptureSource.Clipboard;
        return new TextCaptureResult
        {
            Success = true,
            Text = text,
            PageTitle = windowTitle,
            SourceUsed = TextCaptureSource.Clipboard,
            SourceDescription = "Explicit Clipboard Capture",
            Diagnostics = diag
        };
    }

    public async Task<(bool Success, string Text, string? Error)> RunOcrOnPngAsync(
        byte[] pngBytes,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine is null)
            {
                return (false, string.Empty, "Windows OCR engine is unavailable for the current user profile languages.");
            }

            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(pngBytes.AsBuffer()).AsTask(cancellationToken).ConfigureAwait(false);
            stream.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
            using var softwareBitmap = await decoder.GetSoftwareBitmapAsync().AsTask(cancellationToken).ConfigureAwait(false);
            var ocrResult = await engine.RecognizeAsync(softwareBitmap).AsTask(cancellationToken).ConfigureAwait(false);

            var sb = new StringBuilder();
            foreach (var line in ocrResult.Lines)
            {
                if (!string.IsNullOrWhiteSpace(line.Text))
                {
                    sb.AppendLine(line.Text.Trim());
                }
            }

            var text = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(text)
                ? (false, string.Empty, "Windows OCR completed but no readable text was detected.")
                : (true, text, null);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"OCR error: {ex.Message}");
        }
    }

    public static bool IsMeaningfulContent(string? extracted, string? windowTitle)
    {
        if (string.IsNullOrWhiteSpace(extracted))
        {
            return false;
        }

        var trimmed = extracted.Trim();
        if (!string.IsNullOrWhiteSpace(windowTitle) &&
            string.Equals(trimmed, windowTitle.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (IgnoredShellLabels.Contains(trimmed))
        {
            return false;
        }

        return trimmed.Length >= 16;
    }

    private static bool LooksLikeCode(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return (text.Contains('{') && text.Contains('}'))
            || text.Contains("def ")
            || text.Contains("public static")
            || text.Contains("#include")
            || text.Contains("function ");
    }

    private static string? FindOnPath(string exeName)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), exeName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static (nint Hwnd, string Title, string ProcessName) FindTargetWindow(nint excludeHwnd)
    {
        var fg = Win32Methods.GetForegroundWindow();
        if (fg != nint.Zero && fg != excludeHwnd && Win32Methods.IsWindowVisible(fg) && !Win32Methods.IsIconic(fg))
        {
            var title = ReadTitle(fg);
            if (!string.IsNullOrWhiteSpace(title))
            {
                return (fg, title, ReadProcessName(fg));
            }
        }

        nint current = Win32Methods.GetTopWindow(nint.Zero);
        int guard = 0;
        while (current != nint.Zero && guard++ < 200)
        {
            if (current != excludeHwnd && Win32Methods.IsWindowVisible(current) && !Win32Methods.IsIconic(current))
            {
                var title = ReadTitle(current);
                if (!string.IsNullOrWhiteSpace(title) &&
                    !title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase))
                {
                    return (current, title, ReadProcessName(current));
                }
            }
            current = Win32Methods.GetWindow(current, Win32Methods.GW_HWNDNEXT);
        }

        return (nint.Zero, string.Empty, string.Empty);
    }

    private static string ReadTitle(nint hwnd)
    {
        var sb = new StringBuilder(256);
        int len = Win32Methods.GetWindowText(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static string ReadProcessName(nint hwnd)
    {
        try
        {
            _ = Win32Methods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return string.Empty;
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static (string Text, bool EditorDetected) ExtractViaUiAutomation(
        nint hwnd,
        string windowTitle,
        CancellationToken cancellationToken)
    {
        bool editorDetected = false;
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root is null)
            {
                return (string.Empty, false);
            }

            var doc = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
            if (doc is not null && doc.TryGetCurrentPattern(TextPattern.Pattern, out var tpObj) && tpObj is TextPattern tp)
            {
                var text = tp.DocumentRange.GetText(16000);
                if (IsMeaningfulContent(text, windowTitle))
                {
                    return (text.Trim(), LooksLikeCode(text));
                }
            }

            var sb = new StringBuilder();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(windowTitle))
            {
                seen.Add(windowTitle.Trim());
            }

            // Walk RawView to reach Chromium's internal render elements when exposed
            WalkElements(root, TreeWalker.RawViewWalker, sb, seen, ref editorDetected, depth: 0, maxDepth: 9, refCount: 0, cancellationToken);
            return (sb.ToString().Trim(), editorDetected);
        }
        catch
        {
            return (string.Empty, editorDetected);
        }
    }

    private static int WalkElements(
        AutomationElement element,
        TreeWalker walker,
        StringBuilder sb,
        HashSet<string> seen,
        ref bool editorDetected,
        int depth,
        int maxDepth,
        int refCount,
        CancellationToken cancellationToken)
    {
        if (depth > maxDepth || refCount > 400 || cancellationToken.IsCancellationRequested || sb.Length > 12000)
        {
            return refCount;
        }

        refCount++;
        try
        {
            var ctrlType = element.Current.ControlType;
            if (ctrlType == ControlType.Edit)
            {
                editorDetected = true;
            }

            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var vpObj) && vpObj is ValuePattern vp)
            {
                var val = vp.Current.Value?.Trim();
                if (!string.IsNullOrWhiteSpace(val) && !IgnoredShellLabels.Contains(val) && seen.Add(val))
                {
                    sb.AppendLine(val);
                }
            }
            else if (ctrlType == ControlType.Text || ctrlType == ControlType.Document || ctrlType == ControlType.Edit)
            {
                var name = element.Current.Name?.Trim();
                if (!string.IsNullOrWhiteSpace(name) && name.Length > 1 && !IgnoredShellLabels.Contains(name) && seen.Add(name))
                {
                    sb.AppendLine(name);
                }
            }

            var child = walker.GetFirstChild(element);
            while (child is not null && refCount <= 400 && !cancellationToken.IsCancellationRequested)
            {
                refCount = WalkElements(child, walker, sb, seen, ref editorDetected, depth + 1, maxDepth, refCount, cancellationToken);
                child = walker.GetNextSibling(child);
            }
        }
        catch
        {
            // Ignore transient UIA errors.
        }

        return refCount;
    }
}
