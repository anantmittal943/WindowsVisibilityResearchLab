using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Windows.Services;

public sealed class CdpTargetInfo
{
    public string Id { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string WebSocketDebuggerUrl { get; init; } = string.Empty;
}

public sealed class CdpClientService : ICdpService
{
    private readonly HttpClient _httpClient;
    private int _nextCommandId = 1;

    public CdpClientService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    }

    public async Task<(bool Available, string? VersionInfo, string? Error)> CheckVersionAsync(
        int port,
        CancellationToken cancellationToken = default)
    {
        if (port <= 0 || port > 65535)
        {
            return (false, null, $"Invalid CDP port: {port}");
        }

        try
        {
            using var resp = await _httpClient.GetAsync($"http://127.0.0.1:{port}/json/version", cancellationToken)
                .ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return (false, null, $"CDP /json/version returned HTTP {(int)resp.StatusCode}.");
            }

            var json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var browser = doc.RootElement.TryGetProperty("Browser", out var b) ? b.GetString() : "Chromium";
            var protocol = doc.RootElement.TryGetProperty("Protocol-Version", out var p) ? p.GetString() : "?";
            return (true, $"{browser} (CDP {protocol})", null);
        }
        catch (Exception ex)
        {
            return (false, null, $"CDP unavailable on 127.0.0.1:{port}: {ex.Message}");
        }
    }

    public async Task<IReadOnlyList<CdpTargetInfo>> ListTargetsAsync(int port, CancellationToken cancellationToken = default)
    {
        using var resp = await _httpClient.GetAsync($"http://127.0.0.1:{port}/json/list", cancellationToken)
            .ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseTargets(json);
    }

    public static IReadOnlyList<CdpTargetInfo> ParseTargets(string json)
    {
        var list = new List<CdpTargetInfo>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var type = item.TryGetProperty("type", out var t) ? t.GetString() ?? string.Empty : string.Empty;
            var ws = item.TryGetProperty("webSocketDebuggerUrl", out var w) ? w.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(ws))
            {
                continue;
            }

            list.Add(new CdpTargetInfo
            {
                Id = item.TryGetProperty("id", out var id) ? id.GetString() ?? string.Empty : string.Empty,
                Type = type,
                Title = item.TryGetProperty("title", out var ti) ? ti.GetString() ?? string.Empty : string.Empty,
                Url = item.TryGetProperty("url", out var u) ? u.GetString() ?? string.Empty : string.Empty,
                WebSocketDebuggerUrl = ws
            });
        }

        return list;
    }

    public static CdpTargetInfo? MatchBestPageTarget(IReadOnlyList<CdpTargetInfo> targets, string? preferredWindowTitle)
    {
        var pages = targets
            .Where(t => string.Equals(t.Type, "page", StringComparison.OrdinalIgnoreCase)
                     && !t.Url.StartsWith("devtools://", StringComparison.OrdinalIgnoreCase)
                     && !t.Url.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (pages.Count == 0)
        {
            return targets.FirstOrDefault(t => string.Equals(t.Type, "page", StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(preferredWindowTitle))
        {
            var exactOrSub = pages.FirstOrDefault(p =>
                !string.IsNullOrWhiteSpace(p.Title) &&
                preferredWindowTitle.Contains(p.Title, StringComparison.OrdinalIgnoreCase));
            if (exactOrSub is not null)
            {
                return exactOrSub;
            }
        }

        return pages.FirstOrDefault(p => !p.Url.StartsWith("chrome://", StringComparison.OrdinalIgnoreCase))
            ?? pages[0];
    }

    public async Task<TextCaptureResult> ExtractActivePageAsync(
        int port,
        string? preferredWindowTitle,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var diag = new CaptureDiagnostics
        {
            IsBrowserDetected = true,
            ActiveWindowTitle = preferredWindowTitle ?? string.Empty
        };

        try
        {
            var (avail, _, verErr) = await CheckVersionAsync(port, cancellationToken).ConfigureAwait(false);
            diag.CdpAvailable = avail;
            if (!avail)
            {
                diag.FailureReason = verErr ?? "CDP endpoint not reachable.";
                diag.DurationMs = sw.ElapsedMilliseconds;
                return new TextCaptureResult { Success = false, SourceUsed = TextCaptureSource.None, SourceDescription = diag.FailureReason, Diagnostics = diag };
            }

            var targets = await ListTargetsAsync(port, cancellationToken).ConfigureAwait(false);
            var target = MatchBestPageTarget(targets, preferredWindowTitle);
            if (target is null)
            {
                diag.FailureReason = "No debuggable browser page target found.";
                diag.DurationMs = sw.ElapsedMilliseconds;
                return new TextCaptureResult { Success = false, SourceUsed = TextCaptureSource.None, SourceDescription = diag.FailureReason, Diagnostics = diag };
            }

            diag.PageUrl = target.Url;
            diag.PageTitle = target.Title;

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(target.WebSocketDebuggerUrl), cancellationToken).ConfigureAwait(false);

            var respDoc = await SendCommandAsync(ws, "Runtime.evaluate", new
            {
                expression = StructuredDomExtractionScript,
                returnByValue = true
            }, cancellationToken).ConfigureAwait(false);

            using (respDoc)
            {
                var valueStr = respDoc.RootElement
                    .GetProperty("result")
                    .GetProperty("result")
                    .GetProperty("value")
                    .GetString();

                if (string.IsNullOrWhiteSpace(valueStr))
                {
                    diag.FailureReason = "CDP Runtime.evaluate returned empty payload.";
                    diag.DurationMs = sw.ElapsedMilliseconds;
                    return new TextCaptureResult { Success = false, PageTitle = target.Title, PageUrl = target.Url, Diagnostics = diag };
                }

                return ParseDomExtractionPayload(valueStr, target.Title, target.Url, diag, sw.ElapsedMilliseconds);
            }
        }
        catch (Exception ex)
        {
            diag.FailureReason = $"CDP extraction error: {ex.Message}";
            diag.DurationMs = sw.ElapsedMilliseconds;
            return new TextCaptureResult
            {
                Success = false,
                SourceUsed = TextCaptureSource.None,
                SourceDescription = diag.FailureReason,
                Diagnostics = diag
            };
        }
    }

    public static TextCaptureResult ParseDomExtractionPayload(
        string jsonValue,
        string fallbackTitle,
        string fallbackUrl,
        CaptureDiagnostics diag,
        long elapsedMs)
    {
        using var doc = JsonDocument.Parse(jsonValue);
        var root = doc.RootElement;

        var title = root.TryGetProperty("title", out var t) ? (t.GetString() ?? fallbackTitle) : fallbackTitle;
        var url = root.TryGetProperty("url", out var u) ? (u.GetString() ?? fallbackUrl) : fallbackUrl;
        var headings = root.TryGetProperty("headings", out var h) ? h.GetString() ?? string.Empty : string.Empty;
        var content = root.TryGetProperty("content", out var c) ? c.GetString() ?? string.Empty : string.Empty;
        var editorCode = root.TryGetProperty("editorCode", out var ec) ? ec.GetString() ?? string.Empty : string.Empty;
        var editorKind = root.TryGetProperty("editorKind", out var ek) ? ek.GetString() ?? string.Empty : string.Empty;
        var editorDetected = root.TryGetProperty("editorDetected", out var ed) && ed.GetBoolean();
        var editorPartial = root.TryGetProperty("editorPartial", out var ep) && ep.GetBoolean();
        var inaccessibleFrames = root.TryGetProperty("inaccessibleFrames", out var inf) ? inf.GetInt32() : 0;

        diag.PageTitle = title;
        diag.PageUrl = url;
        diag.EditorDetected = editorDetected;
        diag.EditorExtractionPartial = editorPartial;
        diag.DurationMs = elapsedMs;

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(headings))
        {
            sb.AppendLine("### Headings");
            sb.AppendLine(headings);
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(content))
        {
            sb.AppendLine(content);
        }
        if (!string.IsNullOrWhiteSpace(editorCode))
        {
            sb.AppendLine();
            sb.AppendLine($"### Editor ({editorKind})");
            sb.AppendLine("```");
            sb.AppendLine(editorCode);
            sb.AppendLine("```");
        }
        if (inaccessibleFrames > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"[Note: {inaccessibleFrames} cross-origin iframe(s) could not be read directly via DOM.]");
        }

        var finalText = sb.ToString().Trim();
        diag.ExtractedCharCount = finalText.Length;

        if (string.IsNullOrWhiteSpace(finalText) || string.Equals(finalText, title, StringComparison.OrdinalIgnoreCase))
        {
            diag.IsTitleOnlyWarning = true;
            diag.FailureReason = "DOM extraction returned no meaningful body/editor text beyond page title.";
            return new TextCaptureResult
            {
                Success = false,
                PageTitle = title,
                PageUrl = url,
                SourceUsed = TextCaptureSource.WindowTitleOnly,
                SourceDescription = diag.FailureReason,
                Diagnostics = diag
            };
        }

        diag.SourceUsed = TextCaptureSource.BrowserDom;
        return new TextCaptureResult
        {
            Success = true,
            IsPartial = editorPartial || inaccessibleFrames > 0,
            Text = finalText,
            PageTitle = title,
            PageUrl = url,
            SourceUsed = TextCaptureSource.BrowserDom,
            SourceDescription = $"Chromium CDP DOM ({title})",
            Diagnostics = diag
        };
    }

    public async Task<ScreenshotBackendResult> CapturePageScreenshotAsync(
        int port,
        string? preferredWindowTitle,
        bool fullPage = false,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var (avail, _, err) = await CheckVersionAsync(port, cancellationToken).ConfigureAwait(false);
            if (!avail)
            {
                return new ScreenshotBackendResult
                {
                    Backend = ScreenshotBackendKind.CdpBrowserScreenshot,
                    Success = false,
                    DurationMs = sw.ElapsedMilliseconds,
                    ErrorMessage = err ?? "CDP endpoint unavailable."
                };
            }

            var targets = await ListTargetsAsync(port, cancellationToken).ConfigureAwait(false);
            var target = MatchBestPageTarget(targets, preferredWindowTitle);
            if (target is null)
            {
                return new ScreenshotBackendResult
                {
                    Backend = ScreenshotBackendKind.CdpBrowserScreenshot,
                    Success = false,
                    DurationMs = sw.ElapsedMilliseconds,
                    ErrorMessage = "No active page target found via CDP."
                };
            }

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(target.WebSocketDebuggerUrl), cancellationToken).ConfigureAwait(false);

            using var respDoc = await SendCommandAsync(ws, "Page.captureScreenshot", new
            {
                format = "png",
                fromSurface = true,
                captureBeyondViewport = fullPage
            }, cancellationToken).ConfigureAwait(false);

            var base64 = respDoc.RootElement.GetProperty("result").GetProperty("data").GetString();
            if (string.IsNullOrWhiteSpace(base64))
            {
                return new ScreenshotBackendResult
                {
                    Backend = ScreenshotBackendKind.CdpBrowserScreenshot,
                    Success = false,
                    TargetTitle = target.Title,
                    DurationMs = sw.ElapsedMilliseconds,
                    ErrorMessage = "CDP Page.captureScreenshot returned empty image data."
                };
            }

            var pngBytes = Convert.FromBase64String(base64);
            var analysis = ImageContentValidator.AnalyzePng(pngBytes);

            return new ScreenshotBackendResult
            {
                Backend = ScreenshotBackendKind.CdpBrowserScreenshot,
                Success = !analysis.IsLikelyBlackOrBlank,
                TargetTitle = target.Title,
                Width = analysis.Width,
                Height = analysis.Height,
                DurationMs = sw.ElapsedMilliseconds,
                ImagePng = pngBytes,
                ImageAnalysis = analysis,
                ErrorMessage = analysis.IsLikelyBlackOrBlank ? $"CDP screenshot failed validation: {analysis.Summary}" : null,
                Notes = $"Captured via CDP Page.captureScreenshot ({target.Url})"
            };
        }
        catch (Exception ex)
        {
            return new ScreenshotBackendResult
            {
                Backend = ScreenshotBackendKind.CdpBrowserScreenshot,
                Success = false,
                DurationMs = sw.ElapsedMilliseconds,
                ErrorMessage = $"CDP screenshot error: {ex.Message}"
            };
        }
    }

    public (bool Launched, string Message) LaunchDedicatedChrome(int port)
    {
        if (port <= 0 || port > 65535)
        {
            return (false, "Invalid CDP port.");
        }

        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe")
        ];

        var browserExe = candidates.FirstOrDefault(File.Exists);
        if (browserExe is null)
        {
            return (false, "Neither chrome.exe nor msedge.exe was found in standard installation paths.");
        }

        var profileDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsVisibilityResearchLab",
            "CdpBrowserProfile");
        Directory.CreateDirectory(profileDir);

        var args = $"--remote-debugging-port={port} --remote-debugging-address=127.0.0.1 --user-data-dir=\"{profileDir}\" --no-first-run";
        Process.Start(new ProcessStartInfo
        {
            FileName = browserExe,
            Arguments = args,
            UseShellExecute = true
        });

        return (true, $"Launched {Path.GetFileName(browserExe)} bound to 127.0.0.1:{port} with a dedicated profile.");
    }

    private async Task<JsonDocument> SendCommandAsync(
        ClientWebSocket ws,
        string method,
        object parameters,
        CancellationToken cancellationToken)
    {
        int cmdId = Interlocked.Increment(ref _nextCommandId);
        var payload = JsonSerializer.Serialize(new { id = cmdId, method, @params = parameters });
        var bytes = Encoding.UTF8.GetBytes(payload);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);

        var buffer = new byte[64 * 1024];
        while (ws.State == WebSocketState.Open)
        {
            var sb = new StringBuilder();
            while (true)
            {
                var recv = await ws.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (recv.MessageType == WebSocketMessageType.Close)
                {
                    throw new WebSocketException("CDP WebSocket closed before response arrived.");
                }

                sb.Append(Encoding.UTF8.GetString(buffer, 0, recv.Count));
                if (recv.EndOfMessage)
                {
                    break;
                }
            }

            var doc = JsonDocument.Parse(sb.ToString());
            if (doc.RootElement.TryGetProperty("id", out var idProp) && idProp.GetInt32() == cmdId)
            {
                if (doc.RootElement.TryGetProperty("error", out var errObj))
                {
                    var errMsg = errObj.TryGetProperty("message", out var m) ? m.GetString() : errObj.ToString();
                    doc.Dispose();
                    throw new InvalidOperationException($"CDP error: {errMsg}");
                }
                return doc;
            }
            doc.Dispose();
        }

        throw new WebSocketException("CDP WebSocket disconnected.");
    }

    private const string StructuredDomExtractionScript = """
        (() => {
          const seen = new Set();
          const lines = [];
          const headings = [];
          let inaccessibleFrames = 0;

          const isVisible = (el) => {
            if (!el || el.nodeType !== 1) return false;
            const style = window.getComputedStyle(el);
            if (!style || style.display === 'none' || style.visibility === 'hidden' || style.opacity === '0') return false;
            const rect = el.getBoundingClientRect();
            return rect.width > 0 && rect.height > 0;
          };

          const collectFromRoot = (root) => {
            if (!root) return;
            const hEls = root.querySelectorAll('h1, h2, h3');
            for (const h of hEls) {
              if (!isVisible(h)) continue;
              const t = (h.innerText || '').trim();
              if (t && !seen.has(t)) { seen.add(t); headings.push(t); }
            }

            const candidates = root.querySelectorAll('main, article, section, [role="main"], .question, .problem-statement, p, li, pre, code, label');
            for (const el of candidates) {
              if (el.closest('nav, header, footer, script, style, noscript')) continue;
              if (!isVisible(el)) continue;
              const t = (el.innerText || '').trim();
              if (t && t.length > 2 && !seen.has(t)) {
                seen.add(t);
                lines.push(t);
              }
            }

            const all = root.querySelectorAll('*');
            for (const el of all) {
              if (el.shadowRoot) collectFromRoot(el.shadowRoot);
            }
          };

          collectFromRoot(document);

          const frames = document.querySelectorAll('iframe');
          for (const fr of frames) {
            try {
              if (fr.contentDocument) collectFromRoot(fr.contentDocument);
            } catch (e) {
              inaccessibleFrames++;
            }
          }

          if (lines.length === 0 && document.body && document.body.innerText) {
            lines.push(document.body.innerText.trim());
          }

          let editorCode = '';
          let editorKind = '';
          let editorDetected = false;
          let editorPartial = false;

          try {
            if (window.monaco && monaco.editor && monaco.editor.getModels) {
              const models = monaco.editor.getModels();
              if (models.length > 0) {
                editorDetected = true;
                editorKind = 'Monaco';
                editorCode = models.map(m => m.getValue()).join('\n---\n');
              }
            }
            if (!editorCode && window.ace) {
              const aceEl = document.querySelector('.ace_editor');
              if (aceEl) {
                editorDetected = true;
                editorKind = 'Ace';
                editorCode = ace.edit(aceEl).getValue();
              }
            }
            if (!editorCode) {
              const cm = document.querySelector('.CodeMirror');
              if (cm && cm.CodeMirror) {
                editorDetected = true;
                editorKind = 'CodeMirror5';
                editorCode = cm.CodeMirror.getValue();
              }
            }
            if (!editorCode) {
              const cm6 = document.querySelector('.cm-content');
              if (cm6) {
                editorDetected = true;
                editorKind = 'CodeMirror6';
                editorCode = cm6.innerText;
              }
            }
            if (!editorCode) {
              const ta = Array.from(document.querySelectorAll('textarea')).find(t => isVisible(t) && t.value);
              if (ta) {
                editorDetected = true;
                editorKind = 'Textarea';
                editorCode = ta.value;
              }
            }
            if (!editorCode) {
              const ce = Array.from(document.querySelectorAll('[contenteditable="true"]')).find(e => isVisible(e) && e.innerText);
              if (ce) {
                editorDetected = true;
                editorKind = 'ContentEditable';
                editorCode = ce.innerText;
              }
            }
            if (!editorCode && document.querySelector('canvas')) {
              const canvases = Array.from(document.querySelectorAll('canvas')).filter(isVisible);
              if (canvases.length > 0) {
                editorDetected = true;
                editorKind = 'Canvas';
                editorPartial = true;
              }
            }
          } catch (e) {
            editorPartial = true;
          }

          return JSON.stringify({
            title: document.title || '',
            url: location.href || '',
            headings: headings.slice(0, 15).join('\n'),
            content: lines.join('\n').slice(0, 12000),
            editorCode: editorCode.slice(0, 8000),
            editorKind,
            editorDetected,
            editorPartial,
            inaccessibleFrames
          });
        })()
        """;
}
