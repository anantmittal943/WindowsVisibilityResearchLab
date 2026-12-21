using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.Json;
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
    private readonly HttpClient _httpClient;

    public TextCaptureService(
        IScreenCaptureService screenCaptureService,
        ISettingsService settingsService,
        HttpClient? httpClient = null)
    {
        _screenCaptureService = screenCaptureService;
        _settingsService = settingsService;
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    }

    public async Task<(bool Success, string Text, string SourceDescription)> CaptureForegroundTextAsync(
        nint excludeHwnd = 0,
        CancellationToken cancellationToken = default)
    {
        var res = await CaptureAsync(excludeHwnd, null, cancellationToken).ConfigureAwait(false);
        return (res.Success, res.Text, res.SourceDescription);
    }

    public async Task<TextCaptureResult> CaptureAsync(
        nint excludeHwnd = 0,
        byte[]? regionImagePngForOcr = null,
        CancellationToken cancellationToken = default)
    {
        var diag = new CaptureDiagnostics();

        if (regionImagePngForOcr is { Length: > 0 })
        {
            diag.OcrAttempted = true;
            var (ocrOk, ocrText, ocrErr) = await RunOcrOnPngAsync(regionImagePngForOcr, cancellationToken).ConfigureAwait(false);
            diag.ExtractedCharCount = ocrText.Length;
            diag.SourceUsed = ocrOk ? TextCaptureSource.Ocr : TextCaptureSource.None;
            diag.FailureReason = ocrErr ?? string.Empty;
            diag.EditorDetected = LooksLikeCode(ocrText);
            diag.EditorExtractionPartial = diag.EditorDetected;

            return new TextCaptureResult
            {
                Success = ocrOk,
                Text = ocrText,
                SourceUsed = diag.SourceUsed,
                SourceDescription = ocrOk ? "Selected Region OCR" : (ocrErr ?? "OCR failed."),
                Diagnostics = diag
            };
        }

        var (targetHwnd, windowTitle, processName) = FindTargetWindow(excludeHwnd);
        diag.ActiveWindowTitle = windowTitle;
        diag.ActiveProcessName = processName;
        diag.IsBrowserDetected = BrowserProcessNames.Contains(processName);

        // Layer 1: Chromium DOM extraction via CDP (if browser detected)
        if (diag.IsBrowserDetected)
        {
            int cdpPort = _settingsService.Current.Capture.CdpRemoteDebuggingPort;
            var cdpResult = await TryExtractViaCdpAsync(cdpPort, windowTitle, diag, cancellationToken).ConfigureAwait(false);
            if (cdpResult is not null && cdpResult.Success)
            {
                return cdpResult;
            }
        }

        // Layer 2: UI Automation (filtering out browser shell & window-title-only noise)
        if (targetHwnd != nint.Zero)
        {
            var (uiaText, editorFound) = await Task.Run(
                () => ExtractViaUiAutomation(targetHwnd, windowTitle, cancellationToken),
                cancellationToken).ConfigureAwait(false);

            diag.EditorDetected |= editorFound;

            if (IsMeaningfulContent(uiaText, windowTitle))
            {
                diag.UiaResultSummary = $"Extracted {uiaText.Length} chars via UIA";
                diag.ExtractedCharCount = uiaText.Length;
                diag.SourceUsed = TextCaptureSource.UiAutomation;

                return new TextCaptureResult
                {
                    Success = true,
                    Text = uiaText,
                    PageTitle = windowTitle,
                    SourceUsed = TextCaptureSource.UiAutomation,
                    SourceDescription = $"Accessibility / UI Automation ({processName})",
                    Diagnostics = diag
                };
            }

            diag.UiaResultSummary = string.IsNullOrWhiteSpace(uiaText)
                ? "UIA returned no meaningful text (browser shell or canvas-rendered content)."
                : $"UIA returned shell/title text only ({uiaText.Length} chars).";
        }
        else
        {
            diag.UiaResultSummary = "No active non-overlay target window found.";
        }

        // Layer 3: Active Window OCR fallback (never runs blindly on full desktop)
        if (targetHwnd != nint.Zero && Win32Methods.GetWindowRect(targetHwnd, out var rect))
        {
            diag.OcrAttempted = true;
            int w = Math.Max(1, rect.Right - rect.Left);
            int h = Math.Max(1, rect.Bottom - rect.Top);
            var snap = _screenCaptureService.CaptureRegionOrWindow(
                CaptureMethod.PrintWindow,
                targetHwnd,
                rect.Left, rect.Top, w, h,
                DisplayAffinityMode.None);

            if (!snap.CaptureSucceeded || snap.ImagePng is null)
            {
                snap = _screenCaptureService.CaptureRegionOrWindow(
                    CaptureMethod.DesktopBitBlt,
                    targetHwnd,
                    rect.Left, rect.Top, w, h,
                    DisplayAffinityMode.None);
            }

            if (snap.CaptureSucceeded && snap.ImagePng is not null)
            {
                var (ocrOk, ocrText, ocrErr) = await RunOcrOnPngAsync(snap.ImagePng, cancellationToken).ConfigureAwait(false);
                if (ocrOk && IsMeaningfulContent(ocrText, windowTitle))
                {
                    diag.ExtractedCharCount = ocrText.Length;
                    diag.SourceUsed = TextCaptureSource.Ocr;
                    diag.EditorDetected |= LooksLikeCode(ocrText);
                    if (diag.EditorDetected)
                    {
                        diag.EditorExtractionPartial = true;
                    }

                    return new TextCaptureResult
                    {
                        Success = true,
                        Text = ocrText,
                        PageTitle = windowTitle,
                        SourceUsed = TextCaptureSource.Ocr,
                        SourceDescription = diag.EditorDetected
                            ? $"Windows OCR ({processName}) — code editor text may be partial"
                            : $"Windows OCR ({processName})",
                        Diagnostics = diag
                    };
                }

                if (!string.IsNullOrWhiteSpace(ocrErr))
                {
                    diag.FailureReason = ocrErr;
                }
            }
        }

        // Final check: do not silently return just the browser window title as "success"
        diag.IsTitleOnlyWarning = !string.IsNullOrWhiteSpace(windowTitle);
        diag.SourceUsed = TextCaptureSource.None;
        if (string.IsNullOrWhiteSpace(diag.FailureReason))
        {
            diag.FailureReason = diag.IsBrowserDetected
                ? "Browser page content was not exposed via CDP (launch Chrome/Edge with --remote-debugging-port=9222) or UIA, and OCR extracted no meaningful text. Use Selected Region Screenshot + OCR instead."
                : "No meaningful text could be extracted from the active window.";
        }

        return new TextCaptureResult
        {
            Success = false,
            Text = string.Empty,
            PageTitle = windowTitle,
            SourceUsed = TextCaptureSource.None,
            SourceDescription = diag.FailureReason,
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
                ? (false, string.Empty, "OCR completed but no readable text was detected.")
                : (true, text, null);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"OCR error: {ex.Message}");
        }
    }

    private async Task<TextCaptureResult?> TryExtractViaCdpAsync(
        int port,
        string windowTitle,
        CaptureDiagnostics diag,
        CancellationToken cancellationToken)
    {
        if (port <= 0)
        {
            diag.CdpAvailable = false;
            return null;
        }

        try
        {
            using var resp = await _httpClient.GetAsync($"http://127.0.0.1:{port}/json", cancellationToken)
                .ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                diag.CdpAvailable = false;
                return null;
            }

            var json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            string? wsUrl = null;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var type = item.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (!string.Equals(type, "page", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var title = item.TryGetProperty("title", out var titleProp) ? titleProp.GetString() ?? string.Empty : string.Empty;
                var ws = item.TryGetProperty("webSocketDebuggerUrl", out var wsProp) ? wsProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(ws))
                {
                    continue;
                }

                wsUrl ??= ws;
                if (!string.IsNullOrWhiteSpace(windowTitle) &&
                    windowTitle.Contains(title, StringComparison.OrdinalIgnoreCase))
                {
                    wsUrl = ws;
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(wsUrl))
            {
                diag.CdpAvailable = false;
                return null;
            }

            diag.CdpAvailable = true;
            using var socket = new ClientWebSocket();
            await socket.ConnectAsync(new Uri(wsUrl), cancellationToken).ConfigureAwait(false);

            const string jsExpr = """
                (() => {
                  const title = document.title || '';
                  const bodyText = (document.body && document.body.innerText) ? document.body.innerText.trim() : '';
                  let code = '';
                  let editorDetected = false;
                  try {
                    if (window.monaco && monaco.editor && monaco.editor.getModels) {
                      const models = monaco.editor.getModels();
                      if (models.length > 0) {
                        editorDetected = true;
                        code = models.map(m => m.getValue()).join('\n---\n');
                      }
                    }
                    if (!code) {
                      const cm = document.querySelector('.CodeMirror');
                      if (cm && cm.CodeMirror) { editorDetected = true; code = cm.CodeMirror.getValue(); }
                    }
                    if (!code) {
                      const cm6 = document.querySelector('.cm-content');
                      if (cm6) { editorDetected = true; code = cm6.innerText; }
                    }
                    if (!code) {
                      const ta = document.querySelector('textarea');
                      if (ta && ta.value) { editorDetected = true; code = ta.value; }
                    }
                  } catch (e) {}
                  return JSON.stringify({ title, bodyText, code, editorDetected });
                })()
                """;

            var rpcPayload = JsonSerializer.Serialize(new
            {
                id = 1,
                method = "Runtime.evaluate",
                @params = new { expression = jsExpr, returnByValue = true }
            });

            var bytes = Encoding.UTF8.GetBytes(rpcPayload);
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);

            var buffer = new byte[64 * 1024];
            var sb = new StringBuilder();
            while (socket.State == WebSocketState.Open)
            {
                var recv = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                sb.Append(Encoding.UTF8.GetString(buffer, 0, recv.Count));
                if (recv.EndOfMessage)
                {
                    break;
                }
            }

            using var rpcDoc = JsonDocument.Parse(sb.ToString());
            var valStr = rpcDoc.RootElement
                .GetProperty("result")
                .GetProperty("result")
                .GetProperty("value")
                .GetString();

            if (string.IsNullOrWhiteSpace(valStr))
            {
                return null;
            }

            using var extractedDoc = JsonDocument.Parse(valStr);
            var root = extractedDoc.RootElement;
            var pageTitle = root.GetProperty("title").GetString() ?? windowTitle;
            var bodyText = root.GetProperty("bodyText").GetString() ?? string.Empty;
            var code = root.GetProperty("code").GetString() ?? string.Empty;
            diag.EditorDetected = root.GetProperty("editorDetected").GetBoolean();

            var combined = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(bodyText))
            {
                combined.AppendLine(bodyText.Length > 8000 ? bodyText[..8000] : bodyText);
            }
            if (!string.IsNullOrWhiteSpace(code))
            {
                combined.AppendLine();
                combined.AppendLine("```");
                combined.AppendLine(code.Length > 6000 ? code[..6000] : code);
                combined.AppendLine("```");
            }

            var finalStr = combined.ToString().Trim();
            if (!IsMeaningfulContent(finalStr, pageTitle))
            {
                return null;
            }

            diag.ExtractedCharCount = finalStr.Length;
            diag.SourceUsed = TextCaptureSource.BrowserDom;
            return new TextCaptureResult
            {
                Success = true,
                Text = finalStr,
                PageTitle = pageTitle,
                SourceUsed = TextCaptureSource.BrowserDom,
                SourceDescription = $"Browser DOM (CDP port {port}) — {pageTitle}",
                Diagnostics = diag
            };
        }
        catch
        {
            diag.CdpAvailable = false;
            return null;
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
        return text.Contains('{') && text.Contains('}')
            || text.Contains("def ")
            || text.Contains("public static")
            || text.Contains("#include")
            || text.Contains("function ");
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

            WalkElements(root, sb, seen, ref editorDetected, depth: 0, maxDepth: 8, refCount: 0, cancellationToken);
            return (sb.ToString().Trim(), editorDetected);
        }
        catch
        {
            return (string.Empty, editorDetected);
        }
    }

    private static int WalkElements(
        AutomationElement element,
        StringBuilder sb,
        HashSet<string> seen,
        ref bool editorDetected,
        int depth,
        int maxDepth,
        int refCount,
        CancellationToken cancellationToken)
    {
        if (depth > maxDepth || refCount > 350 || cancellationToken.IsCancellationRequested || sb.Length > 12000)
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

            var child = TreeWalker.ContentViewWalker.GetFirstChild(element);
            while (child is not null && refCount <= 350 && !cancellationToken.IsCancellationRequested)
            {
                refCount = WalkElements(child, sb, seen, ref editorDetected, depth + 1, maxDepth, refCount, cancellationToken);
                child = TreeWalker.ContentViewWalker.GetNextSibling(child);
            }
        }
        catch
        {
            // Ignore transient UIA errors.
        }

        return refCount;
    }
}
