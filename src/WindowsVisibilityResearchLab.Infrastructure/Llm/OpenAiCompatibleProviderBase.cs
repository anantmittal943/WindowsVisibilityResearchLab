using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Infrastructure.Llm;

public abstract class OpenAiCompatibleProviderBase : ILLMProvider
{
    protected readonly HttpClient HttpClient;
    protected readonly ILabLogger Logger;

    protected OpenAiCompatibleProviderBase(HttpClient httpClient, ILabLogger logger)
    {
        HttpClient = httpClient;
        Logger = logger;
    }

    public abstract string ProviderId { get; }
    public abstract string DisplayName { get; }
    public abstract string DefaultBaseUrl { get; }
    public virtual LlmCapabilities Capabilities => new()
    {
        SupportsStreaming = true,
        SupportsModelCatalog = true,
        SupportsCustomBaseUrl = true,
        SupportsSystemPrompt = true,
        SupportsImageInput = true
    };

    protected virtual void AddCustomHeaders(HttpRequestMessage httpRequest, LlmRequest request) { }

    protected virtual bool RequiresApiKey(string baseUrl) => true;

    public async Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        if (!ValidateRequest(request, out var baseUrl, out var errorKind, out var errorMsg))
        {
            return FailedResponse(request.ModelId, errorKind, errorMsg);
        }

        try
        {
            using var httpReq = BuildChatRequest(request, baseUrl, stream: false);
            using var httpResp = await HttpClient.SendAsync(httpReq, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);

            var rawBody = await httpResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!httpResp.IsSuccessStatusCode)
            {
                var (kind, msg) = MapHttpError(httpResp.StatusCode, rawBody);
                return FailedResponse(request.ModelId, kind, msg);
            }

            return ParseNonStreamingResponse(request.ModelId, rawBody);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return FailedResponse(request.ModelId, LlmErrorKind.Cancelled, "Generation cancelled.");
        }
        catch (TaskCanceledException)
        {
            return FailedResponse(request.ModelId, LlmErrorKind.Timeout, "Provider request timed out.");
        }
        catch (HttpRequestException ex)
        {
            return FailedResponse(request.ModelId, LlmErrorKind.NetworkFailure, $"Network error: {ex.Message}");
        }
        catch (Exception ex)
        {
            return FailedResponse(request.ModelId, LlmErrorKind.HttpError, $"Unexpected error: {ex.Message}");
        }
    }

    public async IAsyncEnumerable<LlmStreamChunk> StreamAsync(
        LlmRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!ValidateRequest(request, out var baseUrl, out var errorKind, out var errorMsg))
        {
            yield return new LlmStreamChunk { ErrorKind = errorKind, ErrorMessage = errorMsg, IsCompleted = true };
            yield break;
        }

        HttpResponseMessage? httpResp = null;
        LlmStreamChunk? setupError = null;
        try
        {
            using var httpReq = BuildChatRequest(request, baseUrl, stream: true);
            httpResp = await HttpClient.SendAsync(httpReq, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            setupError = new LlmStreamChunk { ErrorKind = LlmErrorKind.Cancelled, ErrorMessage = "Generation cancelled.", IsCompleted = true };
        }
        catch (TaskCanceledException)
        {
            setupError = new LlmStreamChunk { ErrorKind = LlmErrorKind.Timeout, ErrorMessage = "Provider request timed out.", IsCompleted = true };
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
                var (kind, msg) = MapHttpError(httpResp.StatusCode, errBody);
                yield return new LlmStreamChunk { ErrorKind = kind, ErrorMessage = msg, IsCompleted = true };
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

                var parsed = ParseSseChunk(payload);
                if (parsed is not null)
                {
                    yield return parsed;
                    if (parsed.ErrorKind != LlmErrorKind.None)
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
        var effectiveBase = NormalizeBaseUrl(baseUrl);
        if (!Uri.TryCreate(effectiveBase, UriKind.Absolute, out _))
        {
            return (false, [], $"Invalid base URL: '{effectiveBase}'.");
        }

        if (RequiresApiKey(effectiveBase) && string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, [], $"Missing API key for {DisplayName}.");
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{effectiveBase}/models");
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }

            using var resp = await HttpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                var (_, msg) = MapHttpError(resp.StatusCode, body);
                return (false, [], msg);
            }

            var models = new List<LlmModelInfo>();
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in dataArr.EnumerateArray())
                {
                    var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }
                    var name = item.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : id;
                    var owned = item.TryGetProperty("owned_by", out var ownedProp) ? ownedProp.GetString() : null;
                    models.Add(new LlmModelInfo
                    {
                        Id = id,
                        DisplayName = string.IsNullOrWhiteSpace(name) ? id : name,
                        OwnedBy = owned
                    });
                }
            }

            return (true, models.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToList(), null);
        }
        catch (Exception ex)
        {
            return (false, [], $"Failed to fetch models: {ex.Message}");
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
            SystemPrompt = "Respond concisely.",
            Temperature = 0.0,
            MaxOutputTokens = 16,
            Stream = false,
            ApiKey = request.ApiKey,
            BaseUrl = request.BaseUrl,
            HttpReferer = request.HttpReferer,
            AppTitle = request.AppTitle
        };

        var response = await GenerateAsync(probe, cancellationToken).ConfigureAwait(false);
        return response.IsSuccess
            ? (true, $"Connected to {DisplayName} ({response.ModelId}).")
            : (false, response.ErrorMessage ?? "Connection test failed.");
    }

    public static LlmStreamChunk? ParseSseChunk(string jsonPayload)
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
                    ErrorMessage = errMsg ?? "Streaming error reported by provider.",
                    IsCompleted = true
                };
            }

            string deltaText = string.Empty;
            string? finishReason = null;

            if (root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("delta", out var delta) &&
                    delta.TryGetProperty("content", out var contentProp) &&
                    contentProp.ValueKind == JsonValueKind.String)
                {
                    deltaText = contentProp.GetString() ?? string.Empty;
                }

                if (first.TryGetProperty("finish_reason", out var finishProp) &&
                    finishProp.ValueKind == JsonValueKind.String)
                {
                    finishReason = finishProp.GetString();
                }
            }

            LlmUsage? usage = ParseUsage(root);
            if (string.IsNullOrEmpty(deltaText) && finishReason is null && usage is null)
            {
                return null;
            }

            return new LlmStreamChunk
            {
                DeltaText = deltaText,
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
                ErrorMessage = $"Malformed SSE JSON chunk: {ex.Message}",
                IsCompleted = true
            };
        }
    }

    protected HttpRequestMessage BuildChatRequest(LlmRequest request, string baseUrl, bool stream)
    {
        var bodyObj = new JsonObject
        {
            ["model"] = request.ModelId,
            ["temperature"] = request.Temperature,
            ["max_tokens"] = request.MaxOutputTokens,
            ["stream"] = stream
        };

        var msgArray = new JsonArray();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            msgArray.Add(new JsonObject
            {
                ["role"] = "system",
                ["content"] = request.SystemPrompt
            });
        }

        foreach (var msg in request.Messages)
        {
            if (msg.IsError || msg.Role == ChatRole.System)
            {
                continue;
            }

            var roleStr = msg.Role == ChatRole.Assistant ? "assistant" : "user";
            if (msg.ImageAttachmentPng is { Length: > 0 } && msg.Role == ChatRole.User)
            {
                var contentParts = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = string.IsNullOrWhiteSpace(msg.Content) ? "Analyze this screenshot." : msg.Content },
                    new JsonObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JsonObject
                        {
                            ["url"] = $"data:image/png;base64,{Convert.ToBase64String(msg.ImageAttachmentPng)}"
                        }
                    }
                };
                msgArray.Add(new JsonObject { ["role"] = roleStr, ["content"] = contentParts });
            }
            else
            {
                msgArray.Add(new JsonObject { ["role"] = roleStr, ["content"] = msg.Content });
            }
        }

        bodyObj["messages"] = msgArray;

        var httpReq = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions")
        {
            Content = new StringContent(bodyObj.ToJsonString(), Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(request.ApiKey))
        {
            httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKey);
        }

        AddCustomHeaders(httpReq, request);
        return httpReq;
    }

    private LlmResponse ParseNonStreamingResponse(string modelId, string rawBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            string content = string.Empty;
            string? finishReason = null;

            if (root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("message", out var msgObj) &&
                    msgObj.TryGetProperty("content", out var contentProp) &&
                    contentProp.ValueKind == JsonValueKind.String)
                {
                    content = contentProp.GetString() ?? string.Empty;
                }

                if (first.TryGetProperty("finish_reason", out var finishProp) &&
                    finishProp.ValueKind == JsonValueKind.String)
                {
                    finishReason = finishProp.GetString();
                }
            }

            return new LlmResponse
            {
                Content = content,
                ModelId = root.TryGetProperty("model", out var m) ? (m.GetString() ?? modelId) : modelId,
                ProviderId = ProviderId,
                FinishReason = finishReason,
                Usage = ParseUsage(root),
                IsSuccess = true
            };
        }
        catch (Exception ex)
        {
            return FailedResponse(modelId, LlmErrorKind.HttpError, $"Failed to parse provider response: {ex.Message}");
        }
    }

    private static LlmUsage? ParseUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new LlmUsage
        {
            PromptTokens = usage.TryGetProperty("prompt_tokens", out var p) && p.TryGetInt32(out var pv) ? pv : null,
            CompletionTokens = usage.TryGetProperty("completion_tokens", out var c) && c.TryGetInt32(out var cv) ? cv : null,
            TotalTokens = usage.TryGetProperty("total_tokens", out var t) && t.TryGetInt32(out var tv) ? tv : null
        };
    }

    private bool ValidateRequest(LlmRequest request, out string baseUrl, out LlmErrorKind kind, out string error)
    {
        baseUrl = NormalizeBaseUrl(request.BaseUrl);
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            kind = LlmErrorKind.UnsupportedEndpoint;
            error = $"Unsupported or invalid endpoint URL: '{baseUrl}'.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.ModelId))
        {
            kind = LlmErrorKind.InvalidConfiguration;
            error = $"Model ID is required for {DisplayName}.";
            return false;
        }

        if (RequiresApiKey(baseUrl) && string.IsNullOrWhiteSpace(request.ApiKey))
        {
            kind = LlmErrorKind.MissingApiKey;
            error = $"API key is missing for {DisplayName}. Open Settings to configure it.";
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

    protected static (LlmErrorKind Kind, string Message) MapHttpError(HttpStatusCode statusCode, string rawBody)
    {
        string detail = ExtractErrorMessage(rawBody);
        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                (LlmErrorKind.InvalidApiKey, $"Authentication failed ({(int)statusCode}): {detail}"),
            HttpStatusCode.NotFound =>
                (LlmErrorKind.ModelUnavailable, $"Model or endpoint not found (404): {detail}"),
            HttpStatusCode.TooManyRequests =>
                (LlmErrorKind.RateLimited, $"Rate limit exceeded (429): {detail}"),
            _ => (LlmErrorKind.HttpError, $"HTTP {(int)statusCode} ({statusCode}): {detail}")
        };
    }

    private static string ExtractErrorMessage(string rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return "Empty error body.";
        }

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var msg))
                {
                    return msg.GetString() ?? rawBody;
                }
                return err.ToString();
            }
        }
        catch
        {
            // Return truncated raw text if not JSON.
        }

        return rawBody.Length > 300 ? rawBody[..300] + "..." : rawBody;
    }

    private LlmResponse FailedResponse(string modelId, LlmErrorKind kind, string message)
    {
        Logger.Log(LogLevelEntry.Warning, ProviderId, kind.ToString(), message);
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
