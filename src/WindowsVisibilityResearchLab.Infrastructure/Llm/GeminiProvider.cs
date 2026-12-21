using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Infrastructure.Llm;

public sealed class GeminiProvider : ILLMProvider
{
    private readonly HttpClient _httpClient;
    private readonly ILabLogger _logger;

    public GeminiProvider(HttpClient httpClient, ILabLogger logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public string ProviderId => "Gemini";
    public string DisplayName => "Google Gemini";
    public string DefaultBaseUrl => "https://generativelanguage.googleapis.com/v1beta";
    public LlmCapabilities Capabilities => new()
    {
        SupportsStreaming = true,
        SupportsModelCatalog = true,
        SupportsCustomBaseUrl = true,
        SupportsSystemPrompt = true,
        SupportsImageInput = true
    };

    public async Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        if (!ValidateRequest(request, out var baseUrl, out var kind, out var err))
        {
            return Failed(request.ModelId, kind, err);
        }

        try
        {
            var url = $"{baseUrl}/models/{Uri.EscapeDataString(request.ModelId)}:generateContent";
            using var httpReq = BuildRequest(url, request);
            using var httpResp = await _httpClient.SendAsync(httpReq, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);

            var rawBody = await httpResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!httpResp.IsSuccessStatusCode)
            {
                var (errKind, errMsg) = MapGeminiHttpError(httpResp.StatusCode, rawBody);
                return Failed(request.ModelId, errKind, errMsg);
            }

            return ParseGenerateResponse(request.ModelId, rawBody);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Failed(request.ModelId, LlmErrorKind.Cancelled, "Generation cancelled.");
        }
        catch (TaskCanceledException)
        {
            return Failed(request.ModelId, LlmErrorKind.Timeout, "Gemini request timed out.");
        }
        catch (HttpRequestException ex)
        {
            return Failed(request.ModelId, LlmErrorKind.NetworkFailure, $"Network error: {ex.Message}");
        }
        catch (Exception ex)
        {
            return Failed(request.ModelId, LlmErrorKind.HttpError, $"Unexpected error: {ex.Message}");
        }
    }

    public async IAsyncEnumerable<LlmStreamChunk> StreamAsync(
        LlmRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!ValidateRequest(request, out var baseUrl, out var kind, out var err))
        {
            yield return new LlmStreamChunk { ErrorKind = kind, ErrorMessage = err, IsCompleted = true };
            yield break;
        }

        HttpResponseMessage? httpResp = null;
        LlmStreamChunk? setupError = null;
        try
        {
            var url = $"{baseUrl}/models/{Uri.EscapeDataString(request.ModelId)}:streamGenerateContent?alt=sse";
            using var httpReq = BuildRequest(url, request);
            httpResp = await _httpClient.SendAsync(httpReq, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            setupError = new LlmStreamChunk { ErrorKind = LlmErrorKind.Cancelled, ErrorMessage = "Generation cancelled.", IsCompleted = true };
        }
        catch (TaskCanceledException)
        {
            setupError = new LlmStreamChunk { ErrorKind = LlmErrorKind.Timeout, ErrorMessage = "Gemini request timed out.", IsCompleted = true };
        }
        catch (HttpRequestException ex)
        {
            setupError = new LlmStreamChunk { ErrorKind = LlmErrorKind.NetworkFailure, ErrorMessage = $"Network error: {ex.Message}", IsCompleted = true };
        }

        if (setupError is not null)
        {
            yield return setupError;
            yield break;
        }

        using (httpResp!)
        {
            if (!httpResp.IsSuccessStatusCode)
            {
                var errBody = await httpResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var (errKind, errMsg) = MapGeminiHttpError(httpResp.StatusCode, errBody);
                yield return new LlmStreamChunk { ErrorKind = errKind, ErrorMessage = errMsg, IsCompleted = true };
                yield break;
            }

            await using var stream = await httpResp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var reader = new StreamReader(stream);

            while (!reader.EndOfStream)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    yield return new LlmStreamChunk { ErrorKind = LlmErrorKind.Cancelled, ErrorMessage = "Generation cancelled.", IsCompleted = true };
                    yield break;
                }

                string? line = null;
                bool wasCancelled = false;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                }

                if (wasCancelled)
                {
                    yield return new LlmStreamChunk { ErrorKind = LlmErrorKind.Cancelled, ErrorMessage = "Generation cancelled.", IsCompleted = true };
                    yield break;
                }

                if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal))
                {
                    continue;
                }

                var payload = line["data:".Length..].Trim();
                if (payload == "[DONE]")
                {
                    yield return new LlmStreamChunk { IsCompleted = true };
                    yield break;
                }

                var chunk = ParseGeminiSseChunk(payload);
                if (chunk is not null)
                {
                    yield return chunk;
                    if (chunk.ErrorKind != LlmErrorKind.None)
                    {
                        yield break;
                    }
                }
            }

            yield return new LlmStreamChunk { IsCompleted = true };
        }
    }

    public async Task<(bool Success, IReadOnlyList<LlmModelInfo> Models, string? ErrorMessage)> ListModelsAsync(
        string? apiKey,
        string? baseUrl = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, [], "Missing API key for Google Gemini.");
        }

        var effectiveBase = NormalizeBaseUrl(baseUrl);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{effectiveBase}/models");
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);

            using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                var (_, msg) = MapGeminiHttpError(resp.StatusCode, body);
                return (false, [], msg);
            }

            var models = new List<LlmModelInfo>();
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    var id = name.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                        ? name["models/".Length..]
                        : name;

                    var displayName = item.TryGetProperty("displayName", out var d) ? d.GetString() : id;
                    models.Add(new LlmModelInfo
                    {
                        Id = id,
                        DisplayName = string.IsNullOrWhiteSpace(displayName) ? id : $"{displayName} ({id})",
                        OwnedBy = "Google"
                    });
                }
            }

            return (true, models, null);
        }
        catch (Exception ex)
        {
            return (false, [], $"Failed to fetch Gemini models: {ex.Message}");
        }
    }

    public async Task<(bool Success, string Message)> TestConnectionAsync(
        LlmRequest request,
        CancellationToken cancellationToken = default)
    {
        var probe = new LlmRequest
        {
            ModelId = request.ModelId,
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Reply with OK." }],
            Temperature = 0.0,
            MaxOutputTokens = 16,
            Stream = false,
            ApiKey = request.ApiKey,
            BaseUrl = request.BaseUrl
        };

        var res = await GenerateAsync(probe, cancellationToken).ConfigureAwait(false);
        return res.IsSuccess
            ? (true, $"Connected to Google Gemini ({res.ModelId}).")
            : (false, res.ErrorMessage ?? "Connection test failed.");
    }

    public static LlmStreamChunk? ParseGeminiSseChunk(string jsonPayload)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonPayload);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var errObj))
            {
                var errMsg = errObj.TryGetProperty("message", out var m) ? m.GetString() : errObj.ToString();
                return new LlmStreamChunk
                {
                    ErrorKind = LlmErrorKind.StreamingFailure,
                    ErrorMessage = errMsg ?? "Gemini streaming error.",
                    IsCompleted = true
                };
            }

            var (text, finishReason) = ExtractCandidateText(root);
            var usage = ParseUsage(root);

            if (string.IsNullOrEmpty(text) && finishReason is null && usage is null)
            {
                return null;
            }

            return new LlmStreamChunk
            {
                DeltaText = text,
                FinishReason = finishReason,
                Usage = usage,
                IsCompleted = false
            };
        }
        catch (JsonException ex)
        {
            return new LlmStreamChunk
            {
                ErrorKind = LlmErrorKind.StreamingFailure,
                ErrorMessage = $"Malformed Gemini SSE chunk: {ex.Message}",
                IsCompleted = true
            };
        }
    }

    private static HttpRequestMessage BuildRequest(string url, LlmRequest request)
    {
        var root = new JsonObject();

        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            root["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray
                {
                    new JsonObject { ["text"] = request.SystemPrompt }
                }
            };
        }

        var contents = new JsonArray();
        foreach (var msg in request.Messages)
        {
            if (msg.IsError || msg.Role == ChatRole.System)
            {
                continue;
            }

            var parts = new JsonArray();
            if (!string.IsNullOrWhiteSpace(msg.Content))
            {
                parts.Add(new JsonObject { ["text"] = msg.Content });
            }
            if (msg.ImageAttachmentPng is { Length: > 0 } && msg.Role == ChatRole.User)
            {
                parts.Add(new JsonObject
                {
                    ["inlineData"] = new JsonObject
                    {
                        ["mimeType"] = "image/png",
                        ["data"] = Convert.ToBase64String(msg.ImageAttachmentPng)
                    }
                });
            }

            if (parts.Count == 0)
            {
                parts.Add(new JsonObject { ["text"] = string.Empty });
            }

            contents.Add(new JsonObject
            {
                ["role"] = msg.Role == ChatRole.Assistant ? "model" : "user",
                ["parts"] = parts
            });
        }

        root["contents"] = contents;
        root["generationConfig"] = new JsonObject
        {
            ["temperature"] = request.Temperature,
            ["maxOutputTokens"] = request.MaxOutputTokens
        };

        var httpReq = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(root.ToJsonString(), Encoding.UTF8, "application/json")
        };
        httpReq.Headers.TryAddWithoutValidation("x-goog-api-key", request.ApiKey ?? string.Empty);
        return httpReq;
    }

    private LlmResponse ParseGenerateResponse(string modelId, string rawBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var (text, finishReason) = ExtractCandidateText(root);

            return new LlmResponse
            {
                Content = text,
                ModelId = modelId,
                ProviderId = ProviderId,
                FinishReason = finishReason,
                Usage = ParseUsage(root),
                IsSuccess = true
            };
        }
        catch (Exception ex)
        {
            return Failed(modelId, LlmErrorKind.HttpError, $"Failed to parse Gemini response: {ex.Message}");
        }
    }

    private static (string Text, string? FinishReason) ExtractCandidateText(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            return (string.Empty, null);
        }

        var first = candidates[0];
        string? finishReason = first.TryGetProperty("finishReason", out var fr) && fr.ValueKind == JsonValueKind.String
            ? fr.GetString()
            : null;

        var sb = new StringBuilder();
        if (first.TryGetProperty("content", out var content) &&
            content.TryGetProperty("parts", out var parts) &&
            parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                {
                    sb.Append(textProp.GetString());
                }
            }
        }

        return (sb.ToString(), finishReason);
    }

    private static LlmUsage? ParseUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usageMetadata", out var meta) || meta.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new LlmUsage
        {
            PromptTokens = meta.TryGetProperty("promptTokenCount", out var p) && p.TryGetInt32(out var pv) ? pv : null,
            CompletionTokens = meta.TryGetProperty("candidatesTokenCount", out var c) && c.TryGetInt32(out var cv) ? cv : null,
            TotalTokens = meta.TryGetProperty("totalTokenCount", out var t) && t.TryGetInt32(out var tv) ? tv : null
        };
    }

    private bool ValidateRequest(LlmRequest request, out string baseUrl, out LlmErrorKind kind, out string error)
    {
        baseUrl = NormalizeBaseUrl(request.BaseUrl);
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            kind = LlmErrorKind.UnsupportedEndpoint;
            error = $"Invalid Gemini endpoint URL: '{baseUrl}'.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.ModelId))
        {
            kind = LlmErrorKind.InvalidConfiguration;
            error = "Model ID is required for Google Gemini.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.ApiKey))
        {
            kind = LlmErrorKind.MissingApiKey;
            error = "API key is missing for Google Gemini. Open Settings to configure it.";
            return false;
        }

        kind = LlmErrorKind.None;
        error = string.Empty;
        return true;
    }

    private string NormalizeBaseUrl(string? baseUrl)
    {
        var raw = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();
        return raw.TrimEnd('/');
    }

    private static (LlmErrorKind Kind, string Message) MapGeminiHttpError(HttpStatusCode statusCode, string rawBody)
    {
        string detail = rawBody;
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.TryGetProperty("error", out var err) &&
                err.TryGetProperty("message", out var msg))
            {
                detail = msg.GetString() ?? rawBody;
            }
        }
        catch
        {
            // Keep rawBody fallback.
        }

        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                (LlmErrorKind.InvalidApiKey, $"Gemini authentication failed ({(int)statusCode}): {detail}"),
            HttpStatusCode.NotFound =>
                (LlmErrorKind.ModelUnavailable, $"Gemini model not found (404): {detail}"),
            HttpStatusCode.TooManyRequests =>
                (LlmErrorKind.RateLimited, $"Gemini rate limit exceeded (429): {detail}"),
            _ => (LlmErrorKind.HttpError, $"Gemini HTTP {(int)statusCode}: {detail}")
        };
    }

    private LlmResponse Failed(string modelId, LlmErrorKind kind, string message)
    {
        _logger.Log(LogLevelEntry.Warning, ProviderId, kind.ToString(), message);
        return new LlmResponse
        {
            ModelId = modelId,
            ProviderId = ProviderId,
            IsSuccess = false,
            ErrorKind = kind,
            ErrorMessage = message
        };
    }
}
