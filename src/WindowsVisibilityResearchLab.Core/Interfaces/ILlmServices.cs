using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Core.Interfaces;

public interface ILLMProvider
{
    string ProviderId { get; }
    string DisplayName { get; }
    string DefaultBaseUrl { get; }
    LlmCapabilities Capabilities { get; }

    Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken cancellationToken = default);

    IAsyncEnumerable<LlmStreamChunk> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default);

    Task<(bool Success, IReadOnlyList<LlmModelInfo> Models, string? ErrorMessage)> ListModelsAsync(
        string? apiKey,
        string? baseUrl = null,
        CancellationToken cancellationToken = default);

    Task<(bool Success, string Message)> TestConnectionAsync(
        LlmRequest request,
        CancellationToken cancellationToken = default);
}

public interface IChatEngine
{
    IReadOnlyList<ChatMessage> Messages { get; }
    bool IsGenerating { get; }
    string ActiveProviderId { get; }
    string ActiveModelId { get; }

    event EventHandler? MessagesChanged;
    event EventHandler<ChatMessage>? MessageUpdated;
    event EventHandler<string>? StatusChanged;

    Task<ChatMessage> SendMessageAsync(
        string userText,
        byte[]? imageAttachmentPng = null,
        CancellationToken cancellationToken = default);

    Task StopGenerationAsync();
    Task<ChatMessage?> RetryLastAsync(CancellationToken cancellationToken = default);
    void ClearConversation();
    void NewConversation();
    Task SwitchProviderAsync(string providerId, string? modelId = null);
}

public interface ITextCaptureService
{
    Task<TextCaptureResult> CaptureAsync(
        nint excludeHwnd = 0,
        byte[]? regionImagePngForOcr = null,
        CancellationToken cancellationToken = default);

    Task<(bool Success, string Text, string? Error)> RunOcrOnPngAsync(
        byte[] pngBytes,
        CancellationToken cancellationToken = default);

    Task<(bool Success, string Text, string SourceDescription)> CaptureForegroundTextAsync(
        nint excludeHwnd = 0,
        CancellationToken cancellationToken = default);
}
