namespace WindowsVisibilityResearchLab.Core.Models;

public enum ChatRole
{
    System,
    User,
    Assistant
}

public enum LlmErrorKind
{
    None,
    MissingApiKey,
    InvalidApiKey,
    ModelUnavailable,
    RateLimited,
    Timeout,
    NetworkFailure,
    HttpError,
    StreamingFailure,
    InvalidConfiguration,
    UnsupportedEndpoint,
    Cancelled
}

public sealed class LlmCapabilities
{
    public bool SupportsStreaming { get; init; } = true;
    public bool SupportsModelCatalog { get; init; } = true;
    public bool SupportsCustomBaseUrl { get; init; } = true;
    public bool SupportsSystemPrompt { get; init; } = true;
    public bool SupportsImageInput { get; init; } = false;
}

public sealed class LlmUsage
{
    public int? PromptTokens { get; init; }
    public int? CompletionTokens { get; init; }
    public int? TotalTokens { get; init; }
}

public sealed class ChatMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public ChatRole Role { get; init; }
    public string Content { get; set; } = string.Empty;
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public byte[]? ImageAttachmentPng { get; init; }
    public string? ProviderId { get; set; }
    public string? ModelId { get; set; }
    public LlmUsage? Usage { get; set; }
    public bool IsError { get; set; }
    public bool IsStreaming { get; set; }
}

public sealed class LlmRequest
{
    public required string ModelId { get; init; }
    public required IReadOnlyList<ChatMessage> Messages { get; init; }
    public string? SystemPrompt { get; init; }
    public double Temperature { get; init; } = 0.7;
    public int MaxOutputTokens { get; init; } = 2048;
    public bool Stream { get; init; } = true;
    public string? ApiKey { get; init; }
    public string? BaseUrl { get; init; }
    public string? HttpReferer { get; init; }
    public string? AppTitle { get; init; }
}

public sealed class LlmStreamChunk
{
    public string DeltaText { get; init; } = string.Empty;
    public string? FinishReason { get; init; }
    public LlmUsage? Usage { get; init; }
    public string? ErrorMessage { get; init; }
    public LlmErrorKind ErrorKind { get; init; } = LlmErrorKind.None;
    public bool IsCompleted { get; init; }
}

public sealed class LlmResponse
{
    public string Content { get; init; } = string.Empty;
    public string ModelId { get; init; } = string.Empty;
    public string ProviderId { get; init; } = string.Empty;
    public string? FinishReason { get; init; }
    public LlmUsage? Usage { get; init; }
    public bool IsSuccess { get; init; }
    public LlmErrorKind ErrorKind { get; init; } = LlmErrorKind.None;
    public string? ErrorMessage { get; init; }
}

public sealed class LlmModelInfo
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string? OwnedBy { get; init; }

    public override string ToString() => string.IsNullOrWhiteSpace(DisplayName) ? Id : DisplayName;
}

public sealed class ProviderProfileSettings
{
    public string ProviderId { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public double Temperature { get; set; } = 0.7;
    public int MaxOutputTokens { get; set; } = 2048;
    public bool StreamingEnabled { get; set; } = true;
    public string SystemPrompt { get; set; } = "You are a helpful, concise desktop AI research assistant.";
    public List<string> AvailableModels { get; set; } = [];
    public string? HttpReferer { get; set; }
    public string? AppTitle { get; set; } = "Windows Visibility Research Lab";
}
