using System.Text;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Infrastructure.Llm;

public sealed class ChatEngine : IChatEngine
{
    private readonly IReadOnlyDictionary<string, ILLMProvider> _providers;
    private readonly ISettingsService _settingsService;
    private readonly ISecretStore _secretStore;
    private readonly ILabLogger _logger;
    private readonly List<ChatMessage> _messages = [];
    private CancellationTokenSource? _activeCts;

    public ChatEngine(
        IEnumerable<ILLMProvider> providers,
        ISettingsService settingsService,
        ISecretStore secretStore,
        ILabLogger logger)
    {
        _providers = providers.ToDictionary(p => p.ProviderId, StringComparer.OrdinalIgnoreCase);
        _settingsService = settingsService;
        _secretStore = secretStore;
        _logger = logger;
    }

    public IReadOnlyList<ChatMessage> Messages
    {
        get
        {
            lock (_messages)
            {
                return _messages.ToList();
            }
        }
    }

    public bool IsGenerating { get; private set; }
    public string ActiveProviderId => _settingsService.Current.Providers.ActiveProvider;
    public string ActiveModelId => _settingsService.Current.Providers.GetOrCreateProfile(ActiveProviderId).ModelId;

    public event EventHandler? MessagesChanged;
    public event EventHandler<ChatMessage>? MessageUpdated;
    public event EventHandler<string>? StatusChanged;

    public async Task<ChatMessage> SendMessageAsync(
        string userText,
        byte[]? imageAttachmentPng = null,
        CancellationToken cancellationToken = default)
    {
        if (IsGenerating)
        {
            throw new InvalidOperationException("Generation is already in progress.");
        }

        var userMsg = new ChatMessage
        {
            Role = ChatRole.User,
            Content = userText,
            ImageAttachmentPng = imageAttachmentPng,
            ProviderId = ActiveProviderId,
            ModelId = ActiveModelId
        };

        lock (_messages)
        {
            _messages.Add(userMsg);
        }
        MessagesChanged?.Invoke(this, EventArgs.Empty);

        return await GenerateAssistantReplyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ChatMessage?> RetryLastAsync(CancellationToken cancellationToken = default)
    {
        if (IsGenerating)
        {
            return null;
        }

        lock (_messages)
        {
            if (_messages.Count == 0)
            {
                return null;
            }

            if (_messages[^1].Role == ChatRole.Assistant)
            {
                _messages.RemoveAt(_messages.Count - 1);
            }

            if (_messages.Count == 0 || _messages[^1].Role != ChatRole.User)
            {
                return null;
            }
        }

        MessagesChanged?.Invoke(this, EventArgs.Empty);
        return await GenerateAssistantReplyAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task StopGenerationAsync()
    {
        _activeCts?.Cancel();
        StatusChanged?.Invoke(this, "Stopping...");
        return Task.CompletedTask;
    }

    public void ClearConversation()
    {
        lock (_messages)
        {
            _messages.Clear();
        }
        MessagesChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, "Conversation cleared.");
    }

    public void NewConversation() => ClearConversation();

    public async Task SwitchProviderAsync(string providerId, string? modelId = null)
    {
        if (!_providers.ContainsKey(providerId))
        {
            throw new ArgumentException($"Unknown provider '{providerId}'.", nameof(providerId));
        }

        _settingsService.Current.Providers.ActiveProvider = providerId;
        var profile = _settingsService.Current.Providers.GetOrCreateProfile(providerId);
        if (!string.IsNullOrWhiteSpace(modelId))
        {
            profile.ModelId = modelId;
        }

        await _settingsService.SaveAsync().ConfigureAwait(false);
        StatusChanged?.Invoke(this, $"Switched to {providerId} ({profile.ModelId}).");
        _logger.Log(LogLevelEntry.Information, "ChatEngine", "SwitchProvider",
            $"Active provider switched to {providerId} with model {profile.ModelId}.");
    }

    private async Task<ChatMessage> GenerateAssistantReplyAsync(CancellationToken cancellationToken)
    {
        var providerId = ActiveProviderId;
        var profile = _settingsService.Current.Providers.GetOrCreateProfile(providerId);
        var assistantMsg = new ChatMessage
        {
            Role = ChatRole.Assistant,
            Content = string.Empty,
            ProviderId = providerId,
            ModelId = profile.ModelId,
            IsStreaming = profile.StreamingEnabled
        };

        lock (_messages)
        {
            _messages.Add(assistantMsg);
        }
        MessagesChanged?.Invoke(this, EventArgs.Empty);

        if (!_providers.TryGetValue(providerId, out var provider))
        {
            assistantMsg.IsError = true;
            assistantMsg.IsStreaming = false;
            assistantMsg.Content = $"Provider '{providerId}' is not registered.";
            MessageUpdated?.Invoke(this, assistantMsg);
            return assistantMsg;
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _activeCts = linkedCts;
        IsGenerating = true;
        StatusChanged?.Invoke(this, $"Generating via {provider.DisplayName}...");

        try
        {
            var apiKey = await _secretStore.LoadSecretAsync(providerId, linkedCts.Token).ConfigureAwait(false);
            IReadOnlyList<ChatMessage> snapshot;
            lock (_messages)
            {
                snapshot = _messages.Where(m => m.Id != assistantMsg.Id).ToList();
            }

            var request = new LlmRequest
            {
                ModelId = profile.ModelId,
                Messages = snapshot,
                SystemPrompt = profile.SystemPrompt,
                Temperature = profile.Temperature,
                MaxOutputTokens = profile.MaxOutputTokens,
                Stream = profile.StreamingEnabled && provider.Capabilities.SupportsStreaming,
                ApiKey = apiKey,
                BaseUrl = profile.BaseUrl,
                HttpReferer = profile.HttpReferer,
                AppTitle = profile.AppTitle
            };

            if (request.Stream)
            {
                var sb = new StringBuilder();
                await foreach (var chunk in provider.StreamAsync(request, linkedCts.Token).ConfigureAwait(false))
                {
                    if (chunk.ErrorKind != LlmErrorKind.None)
                    {
                        assistantMsg.IsError = chunk.ErrorKind != LlmErrorKind.Cancelled;
                        assistantMsg.Content = sb.Length > 0
                            ? $"{sb}\n\n[{chunk.ErrorMessage}]"
                            : (chunk.ErrorMessage ?? "Streaming error.");
                        break;
                    }

                    if (!string.IsNullOrEmpty(chunk.DeltaText))
                    {
                        sb.Append(chunk.DeltaText);
                        assistantMsg.Content = sb.ToString();
                        MessageUpdated?.Invoke(this, assistantMsg);
                    }

                    if (chunk.Usage is not null)
                    {
                        assistantMsg.Usage = chunk.Usage;
                    }
                }
            }
            else
            {
                var response = await provider.GenerateAsync(request, linkedCts.Token).ConfigureAwait(false);
                if (response.IsSuccess)
                {
                    assistantMsg.Content = response.Content;
                    assistantMsg.Usage = response.Usage;
                }
                else
                {
                    assistantMsg.IsError = response.ErrorKind != LlmErrorKind.Cancelled;
                    assistantMsg.Content = response.ErrorMessage ?? "Request failed.";
                }
            }

            StatusChanged?.Invoke(this, assistantMsg.IsError ? "Error" : "Ready");
        }
        catch (OperationCanceledException)
        {
            assistantMsg.IsStreaming = false;
            if (string.IsNullOrWhiteSpace(assistantMsg.Content))
            {
                assistantMsg.Content = "[Generation stopped]";
            }
            StatusChanged?.Invoke(this, "Stopped");
        }
        catch (Exception ex)
        {
            assistantMsg.IsError = true;
            assistantMsg.Content = $"Unexpected chat error: {ex.Message}";
            StatusChanged?.Invoke(this, "Error");
            _logger.Log(LogLevelEntry.Error, "ChatEngine", "GenerateError", ex.Message, exception: ex);
        }
        finally
        {
            assistantMsg.IsStreaming = false;
            IsGenerating = false;
            _activeCts = null;
            MessageUpdated?.Invoke(this, assistantMsg);
        }

        return assistantMsg;
    }
}
