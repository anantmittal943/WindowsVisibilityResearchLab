using System.Net;
using System.Text;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Infrastructure;
using WindowsVisibilityResearchLab.Infrastructure.Configuration;
using WindowsVisibilityResearchLab.Infrastructure.Llm;
using WindowsVisibilityResearchLab.Infrastructure.Logging;
using WindowsVisibilityResearchLab.Infrastructure.Security;

namespace WindowsVisibilityResearchLab.Core.Tests;

public sealed class LlmProvidersAndChatEngineTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "WVRL_Llm_" + Guid.NewGuid().ToString("N"));

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        public StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
            {
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }
            return await _handler(request, cancellationToken);
        }
    }

    [Fact]
    public async Task OpenRouterProvider_SendsAttributionHeadersAndParsesSseStream()
    {
        var ssePayload =
            "data: {\"choices\":[{\"delta\":{\"content\":\"Hello \"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"world\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":5,\"completion_tokens\":2,\"total_tokens\":7}}\n\n" +
            "data: [DONE]\n\n";

        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(ssePayload, Encoding.UTF8, "text/event-stream")
        }));

        var paths = new LabPaths(_tempDir);
        var logger = new LabLogger(paths);
        var provider = new OpenRouterProvider(new HttpClient(handler), logger);

        var req = new LlmRequest
        {
            ModelId = "openai/gpt-4o-mini",
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hi" }],
            ApiKey = "sk-or-test",
            HttpReferer = "https://example.local",
            AppTitle = "Visibility Lab"
        };

        var text = new StringBuilder();
        LlmUsage? usage = null;
        await foreach (var chunk in provider.StreamAsync(req))
        {
            text.Append(chunk.DeltaText);
            usage ??= chunk.Usage;
        }

        Assert.Equal("Hello world", text.ToString());
        Assert.Equal(7, usage?.TotalTokens);
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", handler.LastRequest?.RequestUri?.ToString());
        Assert.True(handler.LastRequest?.Headers.Contains("HTTP-Referer"));
        Assert.True(handler.LastRequest?.Headers.Contains("X-OpenRouter-Title"));
    }

    [Fact]
    public async Task NvidiaProvider_AllowsLoopbackCustomNimWithoutApiKey()
    {
        var json = """
            {
              "model": "local-nim",
              "choices": [{ "message": { "content": "NIM ready" }, "finish_reason": "stop" }],
              "usage": { "prompt_tokens": 3, "completion_tokens": 2, "total_tokens": 5 }
            }
            """;

        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        }));

        var paths = new LabPaths(_tempDir);
        var provider = new NvidiaProvider(new HttpClient(handler), new LabLogger(paths));
        var resp = await provider.GenerateAsync(new LlmRequest
        {
            ModelId = "local-nim",
            BaseUrl = "http://127.0.0.1:8000/v1",
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Ping" }],
            Stream = false
        });

        Assert.True(resp.IsSuccess);
        Assert.Equal("NIM ready", resp.Content);
        Assert.Equal("http://127.0.0.1:8000/v1/chat/completions", handler.LastRequest?.RequestUri?.ToString());
    }

    [Fact]
    public async Task GroqProvider_MapsRateLimitErrorCleanly()
    {
        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""{"error":{"message":"Rate limit reached"}}""", Encoding.UTF8, "application/json")
        }));

        var paths = new LabPaths(_tempDir);
        var provider = new GroqProvider(new HttpClient(handler), new LabLogger(paths));
        var resp = await provider.GenerateAsync(new LlmRequest
        {
            ModelId = "llama-3.3-70b-versatile",
            ApiKey = "gsk_test",
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hello" }],
            Stream = false
        });

        Assert.False(resp.IsSuccess);
        Assert.Equal(LlmErrorKind.RateLimited, resp.ErrorKind);
        Assert.Contains("Rate limit", resp.ErrorMessage);
    }

    [Fact]
    public async Task GeminiProvider_UsesNativeFormatAndParsesStream()
    {
        var ssePayload =
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Gemini \"}]}}]}\n\n" +
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"OK\"}]},\"finishReason\":\"STOP\"}],\"usageMetadata\":{\"promptTokenCount\":4,\"candidatesTokenCount\":2,\"totalTokenCount\":6}}\n\n";

        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(ssePayload, Encoding.UTF8, "text/event-stream")
        }));

        var paths = new LabPaths(_tempDir);
        var provider = new GeminiProvider(new HttpClient(handler), new LabLogger(paths));

        var sb = new StringBuilder();
        LlmUsage? usage = null;
        await foreach (var chunk in provider.StreamAsync(new LlmRequest
        {
            ModelId = "gemini-2.5-flash",
            ApiKey = "AIza-test",
            SystemPrompt = "Be concise",
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hi" }]
        }))
        {
            sb.Append(chunk.DeltaText);
            usage ??= chunk.Usage;
        }

        Assert.Equal("Gemini OK", sb.ToString());
        Assert.Equal(6, usage?.TotalTokens);
        Assert.Contains(":streamGenerateContent?alt=sse", handler.LastRequest?.RequestUri?.ToString());
        Assert.True(handler.LastRequest?.Headers.Contains("x-goog-api-key"));
        Assert.Contains("systemInstruction", handler.LastBody);
    }

    [Fact]
    public async Task ChatEngine_SwitchesProvidersWithoutClearingHistory()
    {
        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "data: {\"choices\":[{\"delta\":{\"content\":\"Reply\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n",
                Encoding.UTF8,
                "text/event-stream")
        }));

        var paths = new LabPaths(_tempDir);
        var logger = new LabLogger(paths);
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync();
        var secrets = new DpapiSecretStore(paths, logger);
        await secrets.SaveSecretAsync("OpenRouter", "sk-or-test", ephemeralOnly: true);

        var http = new HttpClient(handler);
        var engine = new ChatEngine(
            [new OpenRouterProvider(http, logger), new GroqProvider(http, logger)],
            settings,
            secrets,
            logger);

        var reply = await engine.SendMessageAsync("Test prompt");
        Assert.Equal("Reply", reply.Content);
        Assert.Equal(2, engine.Messages.Count);

        await engine.SwitchProviderAsync("Groq", "llama-3.3-70b-versatile");
        Assert.Equal("Groq", engine.ActiveProviderId);
        Assert.Equal(2, engine.Messages.Count);
    }

    [Fact]
    public async Task ChatEngine_SendsMultimodalImageAttachment_InBase64Payload()
    {
        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "data: {\"choices\":[{\"delta\":{\"content\":\"Analyzed image\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n",
                Encoding.UTF8,
                "text/event-stream")
        }));

        var paths = new LabPaths(_tempDir);
        var logger = new LabLogger(paths);
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync();
        var secrets = new DpapiSecretStore(paths, logger);
        await secrets.SaveSecretAsync("OpenRouter", "sk-or-test", ephemeralOnly: true);

        var engine = new ChatEngine(
            [new OpenRouterProvider(new HttpClient(handler), logger)],
            settings,
            secrets,
            logger);

        byte[] samplePng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        var reply = await engine.SendMessageAsync("Explain this question", samplePng);

        Assert.Equal("Analyzed image", reply.Content);
        Assert.NotNull(handler.LastBody);
        Assert.Contains("data:image/png;base64,", handler.LastBody);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
