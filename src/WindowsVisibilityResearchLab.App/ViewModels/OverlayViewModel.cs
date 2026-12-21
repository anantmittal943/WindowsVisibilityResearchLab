using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using WindowsVisibilityResearchLab.App.Helpers;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.App.ViewModels;

public sealed class ChatMessageViewModel : ObservableObject
{
    private string _content = string.Empty;
    private bool _isStreaming;
    private bool _isError;
    private string _usageSummary = string.Empty;

    public ChatMessageViewModel(ChatMessage model)
    {
        Id = model.Id;
        Role = model.Role;
        ProviderId = model.ProviderId ?? string.Empty;
        ModelId = model.ModelId ?? string.Empty;
        _content = model.Content;
        _isStreaming = model.IsStreaming;
        _isError = model.IsError;
        UpdateUsage(model.Usage);
        RebuildSegments();
    }

    public Guid Id { get; }
    public ChatRole Role { get; }
    public bool IsUser => Role == ChatRole.User;
    public bool IsAssistant => Role == ChatRole.Assistant;
    public string RoleLabel => IsUser ? "You" : $"{ProviderId} · {ModelId}";
    public string ProviderId { get; }
    public string ModelId { get; }

    public ObservableCollection<MessageSegment> Segments { get; } = [];

    public string Content
    {
        get => _content;
        set
        {
            if (SetProperty(ref _content, value))
            {
                RebuildSegments();
            }
        }
    }

    public bool IsStreaming { get => _isStreaming; set => SetProperty(ref _isStreaming, value); }
    public bool IsError { get => _isError; set => SetProperty(ref _isError, value); }
    public string UsageSummary { get => _usageSummary; set => SetProperty(ref _usageSummary, value); }

    public void UpdateFrom(ChatMessage model)
    {
        Content = model.Content;
        IsStreaming = model.IsStreaming;
        IsError = model.IsError;
        UpdateUsage(model.Usage);
    }

    private void UpdateUsage(LlmUsage? usage)
    {
        if (usage is null)
        {
            UsageSummary = string.Empty;
            return;
        }

        UsageSummary = $"Tokens: in={usage.PromptTokens?.ToString() ?? "?"} out={usage.CompletionTokens?.ToString() ?? "?"} total={usage.TotalTokens?.ToString() ?? "?"}";
    }

    private void RebuildSegments()
    {
        Segments.Clear();
        foreach (var seg in MarkdownSegmentParser.Parse(_content))
        {
            Segments.Add(seg);
        }
    }
}

public sealed class OverlayViewModel : ObservableObject
{
    private readonly IChatEngine _chatEngine;
    private readonly IReadOnlyDictionary<string, ILLMProvider> _providers;
    private readonly ISettingsService _settingsService;
    private readonly ISecretStore _secretStore;
    private readonly IScreenCaptureService _captureService;
    private readonly IScreenshotBackendService _screenshotBackendService;
    private readonly ITextCaptureService _textCaptureService;
    private readonly ICdpService _cdpService;
    private readonly ILabLogger _logger;

    private string _selectedProviderId = "OpenRouter";
    private string _selectedModelId = "openai/gpt-4o-mini";
    private string _inputText = string.Empty;
    private string _attachedCaptureText = string.Empty;
    private string _attachedCaptureSource = string.Empty;
    private bool _hasTextCaptureContext;
    private bool _hasCaptureWarning;
    private string _captureWarningText = string.Empty;
    private bool _showDiagnostics;
    private string _diagnosticsSummary = "No capture run yet.";

    private TextCaptureBackendKind _selectedTextBackend = TextCaptureBackendKind.Automatic;
    private ScreenshotBackendKind _selectedScreenshotBackend = ScreenshotBackendKind.Automatic;
    private ScreenshotCaptureMode _selectedScreenshotMode = ScreenshotCaptureMode.SelectedRegion;
    private byte[]? _attachedScreenshotPng;
    private BitmapImage? _attachedScreenshotPreview;
    private bool _hasScreenshotAttachment;
    private string _screenshotBoundsText = string.Empty;

    private bool _isGenerating;
    private bool _isCollapsed;
    private bool _isCompactMode;
    private bool _isPassiveMode;
    private bool _isTopmost = true;
    private double _opacity = 0.95;
    private string _generationStatus = "Ready";
    private string _connectionStatus = "Key not checked";
    private string _tokenUsageText = string.Empty;
    private string _captureStatusText = string.Empty;
    private string _shortcutWarningText = string.Empty;

    public OverlayViewModel(
        IChatEngine chatEngine,
        IEnumerable<ILLMProvider> providers,
        ISettingsService settingsService,
        ISecretStore secretStore,
        IScreenCaptureService captureService,
        IScreenshotBackendService screenshotBackendService,
        ITextCaptureService textCaptureService,
        ICdpService cdpService,
        ILabLogger logger)
    {
        _chatEngine = chatEngine;
        _providers = providers.ToDictionary(p => p.ProviderId, StringComparer.OrdinalIgnoreCase);
        _settingsService = settingsService;
        _secretStore = secretStore;
        _captureService = captureService;
        _screenshotBackendService = screenshotBackendService;
        _textCaptureService = textCaptureService;
        _cdpService = cdpService;
        _logger = logger;

        foreach (var id in _providers.Keys)
        {
            AvailableProviders.Add(id);
        }

        _chatEngine.MessagesChanged += (_, _) => Application.Current?.Dispatcher.InvokeAsync(SyncMessages);
        _chatEngine.MessageUpdated += (_, msg) => Application.Current?.Dispatcher.InvokeAsync(() => UpdateSingleMessage(msg));
        _chatEngine.StatusChanged += (_, status) => Application.Current?.Dispatcher.InvokeAsync(() => GenerationStatus = status);

        SendCommand = new AsyncRelayCommand(_ => SendAsync(),
            _ => !IsGenerating && (!string.IsNullOrWhiteSpace(InputText) || HasTextCaptureContext || HasScreenshotAttachment));
        StopCommand = new AsyncRelayCommand(_ => _chatEngine.StopGenerationAsync(), _ => IsGenerating);
        RetryCommand = new AsyncRelayCommand(_ => _chatEngine.RetryLastAsync(), _ => !IsGenerating && Messages.Count > 0);
        ClearConversationCommand = new RelayCommand(_ => { _chatEngine.ClearConversation(); TokenUsageText = string.Empty; });
        NewConversationCommand = new RelayCommand(_ => { _chatEngine.NewConversation(); TokenUsageText = string.Empty; });
        ClearContextAndPromptCommand = new RelayCommand(_ =>
        {
            InputText = string.Empty;
            ClearTextContext();
            ClearScreenshotAttachment();
            CaptureStatusText = "Cleared prompt and capture context.";
        });
        ClearTextContextCommand = new RelayCommand(_ => ClearTextContext());
        ClearAttachmentCommand = new RelayCommand(_ => ClearScreenshotAttachment());
        RefreshModelsCommand = new AsyncRelayCommand(_ => RefreshModelsAsync());
        CaptureTextCommand = new AsyncRelayCommand(_ => CaptureTextAsync());
        CaptureScreenshotCommand = new AsyncRelayCommand(_ => CaptureScreenshotAsync());
        ExtractOcrFromScreenshotCommand = new AsyncRelayCommand(_ => ExtractOcrFromScreenshotAsync(), _ => HasScreenshotAttachment);
        RunRegionOcrFallbackCommand = new AsyncRelayCommand(_ => RunRegionOcrFallbackAsync());
        LaunchCdpChromeCommand = new RelayCommand(_ =>
        {
            var (_, msg) = _cdpService.LaunchDedicatedChrome(_settingsService.Current.Capture.CdpRemoteDebuggingPort);
            CaptureStatusText = msg;
        });
        ApplyQuickPromptCommand = new RelayCommand(p => ApplyQuickPrompt(p?.ToString() ?? string.Empty));
        ToggleDiagnosticsCommand = new RelayCommand(_ => ShowDiagnostics = !ShowDiagnostics);

        LoadFromSettings();
    }

    public ObservableCollection<string> AvailableProviders { get; } = [];
    public ObservableCollection<string> AvailableModels { get; } = [];
    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];
    public TextCaptureBackendKind[] TextBackends { get; } = Enum.GetValues<TextCaptureBackendKind>();
    public ScreenshotBackendKind[] ScreenshotBackends { get; } = Enum.GetValues<ScreenshotBackendKind>();
    public ScreenshotCaptureMode[] ScreenshotModes { get; } =
    [
        ScreenshotCaptureMode.SelectedRegion,
        ScreenshotCaptureMode.ActiveWindow,
        ScreenshotCaptureMode.ActiveBrowserContent
    ];

    public event EventHandler? ScrollToBottomRequested;
    public Func<nint>? GetOverlayHandle { get; set; }
    public Action? HideOverlayForCapture { get; set; }
    public Action? RestoreOverlayAfterCapture { get; set; }
    public Func<(bool Confirmed, int Left, int Top, int Width, int Height)>? PromptRegionSelection { get; set; }

    public string SelectedProviderId
    {
        get => _selectedProviderId;
        set
        {
            if (SetProperty(ref _selectedProviderId, value) && !string.IsNullOrWhiteSpace(value))
            {
                _ = OnProviderChangedAsync(value);
            }
        }
    }

    public string SelectedModelId
    {
        get => _selectedModelId;
        set
        {
            if (SetProperty(ref _selectedModelId, value) && !string.IsNullOrWhiteSpace(value))
            {
                var profile = _settingsService.Current.Providers.GetOrCreateProfile(SelectedProviderId);
                if (!string.Equals(profile.ModelId, value, StringComparison.Ordinal))
                {
                    profile.ModelId = value;
                    _ = _settingsService.SaveAsync();
                }
            }
        }
    }

    public TextCaptureBackendKind SelectedTextBackend
    {
        get => _selectedTextBackend;
        set
        {
            if (SetProperty(ref _selectedTextBackend, value))
            {
                _settingsService.Current.Capture.PreferredTextBackend = value;
                _ = _settingsService.SaveAsync();
            }
        }
    }

    public ScreenshotBackendKind SelectedScreenshotBackend
    {
        get => _selectedScreenshotBackend;
        set
        {
            if (SetProperty(ref _selectedScreenshotBackend, value))
            {
                _settingsService.Current.Capture.PreferredScreenshotBackend = value;
                _ = _settingsService.SaveAsync();
            }
        }
    }

    public ScreenshotCaptureMode SelectedScreenshotMode
    {
        get => _selectedScreenshotMode;
        set
        {
            if (SetProperty(ref _selectedScreenshotMode, value))
            {
                _settingsService.Current.Capture.PreferredScreenshotMode = value;
                _ = _settingsService.SaveAsync();
            }
        }
    }

    public string InputText { get => _inputText; set => SetProperty(ref _inputText, value); }
    public string AttachedCaptureText
    {
        get => _attachedCaptureText;
        set
        {
            if (SetProperty(ref _attachedCaptureText, value))
            {
                HasTextCaptureContext = !string.IsNullOrWhiteSpace(value);
            }
        }
    }
    public string AttachedCaptureSource { get => _attachedCaptureSource; set => SetProperty(ref _attachedCaptureSource, value); }
    public bool HasTextCaptureContext { get => _hasTextCaptureContext; set => SetProperty(ref _hasTextCaptureContext, value); }
    public bool HasCaptureWarning { get => _hasCaptureWarning; set => SetProperty(ref _hasCaptureWarning, value); }
    public string CaptureWarningText { get => _captureWarningText; set => SetProperty(ref _captureWarningText, value); }
    public bool ShowDiagnostics { get => _showDiagnostics; set => SetProperty(ref _showDiagnostics, value); }
    public string DiagnosticsSummary { get => _diagnosticsSummary; set => SetProperty(ref _diagnosticsSummary, value); }

    public BitmapImage? AttachedScreenshotPreview { get => _attachedScreenshotPreview; set => SetProperty(ref _attachedScreenshotPreview, value); }
    public bool HasScreenshotAttachment { get => _hasScreenshotAttachment; set => SetProperty(ref _hasScreenshotAttachment, value); }
    public string ScreenshotBoundsText { get => _screenshotBoundsText; set => SetProperty(ref _screenshotBoundsText, value); }

    public bool IsGenerating { get => _isGenerating; set => SetProperty(ref _isGenerating, value); }
    public bool IsCollapsed { get => _isCollapsed; set => SetProperty(ref _isCollapsed, value); }
    public bool IsCompactMode { get => _isCompactMode; set => SetProperty(ref _isCompactMode, value); }
    public bool IsPassiveMode { get => _isPassiveMode; set => SetProperty(ref _isPassiveMode, value); }
    public bool IsTopmost { get => _isTopmost; set => SetProperty(ref _isTopmost, value); }
    public double OverlayOpacity { get => _opacity; set => SetProperty(ref _opacity, value); }
    public string GenerationStatus { get => _generationStatus; set => SetProperty(ref _generationStatus, value); }
    public string ConnectionStatus { get => _connectionStatus; set => SetProperty(ref _connectionStatus, value); }
    public string TokenUsageText { get => _tokenUsageText; set => SetProperty(ref _tokenUsageText, value); }
    public string CaptureStatusText { get => _captureStatusText; set => SetProperty(ref _captureStatusText, value); }
    public string ShortcutWarningText { get => _shortcutWarningText; set => SetProperty(ref _shortcutWarningText, value); }

    public AsyncRelayCommand SendCommand { get; }
    public AsyncRelayCommand StopCommand { get; }
    public AsyncRelayCommand RetryCommand { get; }
    public RelayCommand ClearConversationCommand { get; }
    public RelayCommand NewConversationCommand { get; }
    public RelayCommand ClearContextAndPromptCommand { get; }
    public RelayCommand ClearTextContextCommand { get; }
    public RelayCommand ClearAttachmentCommand { get; }
    public AsyncRelayCommand RefreshModelsCommand { get; }
    public AsyncRelayCommand CaptureTextCommand { get; }
    public AsyncRelayCommand CaptureScreenshotCommand { get; }
    public AsyncRelayCommand ExtractOcrFromScreenshotCommand { get; }
    public AsyncRelayCommand RunRegionOcrFallbackCommand { get; }
    public RelayCommand LaunchCdpChromeCommand { get; }
    public RelayCommand ApplyQuickPromptCommand { get; }
    public RelayCommand ToggleDiagnosticsCommand { get; }

    public void LoadFromSettings()
    {
        var settings = _settingsService.Current;
        _opacity = Math.Clamp(settings.Overlay.Opacity, 0.25, 1.0);
        _isTopmost = settings.Overlay.Topmost;
        _isPassiveMode = settings.Overlay.NonActivating;
        _selectedTextBackend = settings.Capture.PreferredTextBackend;
        _selectedScreenshotBackend = settings.Capture.PreferredScreenshotBackend;
        _selectedScreenshotMode = settings.Capture.PreferredScreenshotMode;

        var providerId = settings.Providers.ActiveProvider;
        if (!_providers.ContainsKey(providerId))
        {
            providerId = AvailableProviders.FirstOrDefault() ?? "OpenRouter";
        }

        _selectedProviderId = providerId;
        var profile = settings.Providers.GetOrCreateProfile(providerId);
        _selectedModelId = profile.ModelId;
        PopulateModelList(profile);
        UpdateConnectionStatus(providerId);

        OnPropertyChanged(nameof(OverlayOpacity));
        OnPropertyChanged(nameof(IsTopmost));
        OnPropertyChanged(nameof(IsPassiveMode));
        OnPropertyChanged(nameof(SelectedTextBackend));
        OnPropertyChanged(nameof(SelectedScreenshotBackend));
        OnPropertyChanged(nameof(SelectedScreenshotMode));
        OnPropertyChanged(nameof(SelectedProviderId));
        OnPropertyChanged(nameof(SelectedModelId));
    }

    public void SetShortcutWarnings(IReadOnlyList<string> warnings)
    {
        ShortcutWarningText = warnings.Count == 0
            ? string.Empty
            : string.Join(" | ", warnings);
    }

    private async Task OnProviderChangedAsync(string providerId)
    {
        var profile = _settingsService.Current.Providers.GetOrCreateProfile(providerId);
        await _chatEngine.SwitchProviderAsync(providerId, profile.ModelId);
        PopulateModelList(profile);
        _selectedModelId = profile.ModelId;
        OnPropertyChanged(nameof(SelectedModelId));
        UpdateConnectionStatus(providerId);
    }

    private void PopulateModelList(ProviderProfileSettings profile)
    {
        AvailableModels.Clear();
        if (!string.IsNullOrWhiteSpace(profile.ModelId))
        {
            AvailableModels.Add(profile.ModelId);
        }
        foreach (var m in profile.AvailableModels)
        {
            if (!AvailableModels.Contains(m))
            {
                AvailableModels.Add(m);
            }
        }
    }

    private void UpdateConnectionStatus(string providerId)
    {
        if (_secretStore.HasSecret(providerId))
        {
            ConnectionStatus = _secretStore.IsEphemeral(providerId)
                ? $"{providerId}: Ephemeral key loaded"
                : $"{providerId}: DPAPI key configured";
        }
        else
        {
            ConnectionStatus = $"{providerId}: No API key configured";
        }
    }

    private void ApplyQuickPrompt(string instruction)
    {
        if (string.IsNullOrWhiteSpace(instruction)) return;
        InputText = string.IsNullOrWhiteSpace(InputText)
            ? instruction
            : $"{InputText.TrimEnd()}\n{instruction}";
    }

    private async Task SendAsync()
    {
        var userPrompt = InputText.Trim();
        var contextText = AttachedCaptureText.Trim();
        var image = _attachedScreenshotPng;

        if (string.IsNullOrWhiteSpace(userPrompt) && string.IsNullOrWhiteSpace(contextText) && image is null)
        {
            return;
        }

        if (image is not null && _providers.TryGetValue(SelectedProviderId, out var provider) &&
            !provider.Capabilities.SupportsImageInput)
        {
            CaptureWarningText = $"{provider.DisplayName} does not support multimodal image input. Click 'OCR Text' to extract text first.";
            HasCaptureWarning = true;
            return;
        }

        var combinedPrompt = BuildCombinedPrompt(userPrompt, contextText);

        InputText = string.Empty;
        ClearTextContext();
        ClearScreenshotAttachment();
        IsGenerating = true;
        try
        {
            var reply = await _chatEngine.SendMessageAsync(combinedPrompt, image);
            if (reply.Usage is not null)
            {
                TokenUsageText = $"Tokens: in={reply.Usage.PromptTokens?.ToString() ?? "?"} out={reply.Usage.CompletionTokens?.ToString() ?? "?"} total={reply.Usage.TotalTokens?.ToString() ?? "?"}";
            }
        }
        finally
        {
            IsGenerating = false;
        }
    }

    public static string BuildCombinedPrompt(string userPrompt, string capturedContext)
    {
        if (string.IsNullOrWhiteSpace(capturedContext))
        {
            return userPrompt;
        }

        if (string.IsNullOrWhiteSpace(userPrompt))
        {
            return $"Captured context:\n\n{capturedContext}";
        }

        return $"{userPrompt}\n\n--- Captured Context ---\n{capturedContext}";
    }

    private async Task RefreshModelsAsync()
    {
        if (!_providers.TryGetValue(SelectedProviderId, out var provider))
        {
            return;
        }

        GenerationStatus = $"Fetching models for {provider.DisplayName}...";
        var key = await _secretStore.LoadSecretAsync(SelectedProviderId);
        var profile = _settingsService.Current.Providers.GetOrCreateProfile(SelectedProviderId);
        var (ok, models, err) = await provider.ListModelsAsync(key, profile.BaseUrl);
        if (!ok)
        {
            GenerationStatus = err ?? "Failed to refresh models.";
            return;
        }

        profile.AvailableModels = models.Select(m => m.Id).Take(100).ToList();
        await _settingsService.SaveAsync();
        PopulateModelList(profile);
        GenerationStatus = $"Loaded {models.Count} models from {provider.DisplayName}.";
    }

    private async Task CaptureTextAsync()
    {
        nint hwnd = GetOverlayHandle?.Invoke() ?? nint.Zero;
        GenerationStatus = $"Capturing via {SelectedTextBackend}...";
        HasCaptureWarning = false;
        CaptureWarningText = string.Empty;

        var res = await _textCaptureService.CaptureAsync(hwnd, preferredBackend: SelectedTextBackend);
        UpdateDiagnosticsDisplay(res.Diagnostics);

        if (!res.Success)
        {
            HasCaptureWarning = true;
            CaptureWarningText = res.Diagnostics.IsTitleOnlyWarning
                ? $"Only window title was visible ('{res.PageTitle}'). {res.Diagnostics.FailureReason}"
                : res.SourceDescription;
            CaptureStatusText = "Text capture incomplete — try Region OCR or CDP Chrome.";
            GenerationStatus = "Capture incomplete";
            return;
        }

        AttachedCaptureText = res.Text;
        AttachedCaptureSource = res.SourceDescription;
        if (res.Diagnostics.EditorExtractionPartial)
        {
            HasCaptureWarning = true;
            CaptureWarningText = "Code editor detected via OCR/accessibility; verify indentation or clipped lines before sending.";
        }

        CaptureStatusText = $"Context attached from {res.SourceDescription} ({res.Text.Length} chars).";
        GenerationStatus = "Context ready";
        _logger.Log(LogLevelEntry.Information, "Overlay", "CaptureText",
            $"Captured {res.Text.Length} chars via {res.SourceUsed}.");
    }

    private async Task CaptureScreenshotAsync()
    {
        nint overlayHwnd = GetOverlayHandle?.Invoke() ?? nint.Zero;
        HasCaptureWarning = false;
        CaptureWarningText = string.Empty;

        try
        {
            HideOverlayForCapture?.Invoke();
            await Task.Delay(160);

            int regionLeft = 0, regionTop = 0, regionWidth = 0, regionHeight = 0;
            if (SelectedScreenshotMode == ScreenshotCaptureMode.SelectedRegion)
            {
                if (PromptRegionSelection is null)
                {
                    CaptureStatusText = "Region selection UI unavailable.";
                    return;
                }

                var (confirmed, left, top, width, height) = PromptRegionSelection();
                if (!confirmed)
                {
                    CaptureStatusText = "Region selection cancelled.";
                    GenerationStatus = "Ready";
                    return;
                }

                // Allow DWM to finish compositing away the selection overlay before capture
                await Task.Delay(100);
                regionLeft = left;
                regionTop = top;
                regionWidth = width;
                regionHeight = height;
            }

            var res = await _screenshotBackendService.CaptureAsync(
                SelectedScreenshotBackend,
                SelectedScreenshotMode,
                overlayHwnd,
                regionLeft, regionTop, regionWidth, regionHeight);

            if (res.Success && res.ImagePng is not null)
            {
                _attachedScreenshotPng = res.ImagePng;
                AttachedScreenshotPreview = BytesToBitmap(res.ImagePng);
                HasScreenshotAttachment = true;
                ScreenshotBoundsText = $"{res.Backend} · {res.Width}x{res.Height} ({res.DurationMs} ms)";
                CaptureStatusText = $"Attached {res.Width}x{res.Height} PNG via {res.Backend}.";
                GenerationStatus = "Screenshot ready";
                _logger.Log(LogLevelEntry.Information, "Overlay", "CaptureScreenshot",
                    $"Captured {res.Width}x{res.Height} via {res.Backend} ({SelectedScreenshotMode}).");
            }
            else
            {
                HasCaptureWarning = true;
                CaptureWarningText = $"Screenshot failed/rejected ({res.Backend}): {res.ErrorMessage ?? res.Notes}. Try another backend or SelectedRegion.";
                CaptureStatusText = "Screenshot rejected or failed.";
                GenerationStatus = "Screenshot warning";
            }
        }
        finally
        {
            RestoreOverlayAfterCapture?.Invoke();
        }
    }

    private async Task ExtractOcrFromScreenshotAsync()
    {
        if (_attachedScreenshotPng is null)
        {
            return;
        }

        GenerationStatus = "Running Windows OCR on attached screenshot...";
        var res = await _textCaptureService.CaptureAsync(regionImagePngForOcr: _attachedScreenshotPng);
        UpdateDiagnosticsDisplay(res.Diagnostics);

        if (res.Success)
        {
            AttachedCaptureText = string.IsNullOrWhiteSpace(AttachedCaptureText)
                ? res.Text
                : $"{AttachedCaptureText.TrimEnd()}\n\n{res.Text}";
            AttachedCaptureSource = "Windows OCR (from screenshot)";
            HasCaptureWarning = res.Diagnostics.EditorExtractionPartial;
            CaptureWarningText = res.Diagnostics.EditorExtractionPartial
                ? "Code detected via OCR; inspect for clipped or misread characters."
                : string.Empty;
            CaptureStatusText = $"Extracted {res.Text.Length} chars via Windows OCR.";
            GenerationStatus = "OCR complete";
        }
        else
        {
            HasCaptureWarning = true;
            CaptureWarningText = res.SourceDescription;
            GenerationStatus = "OCR failed";
        }
    }

    private async Task RunRegionOcrFallbackAsync()
    {
        SelectedScreenshotMode = ScreenshotCaptureMode.SelectedRegion;
        await CaptureScreenshotAsync();
        if (HasScreenshotAttachment)
        {
            await ExtractOcrFromScreenshotAsync();
        }
    }

    private void UpdateDiagnosticsDisplay(CaptureDiagnostics d)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Process: {(string.IsNullOrWhiteSpace(d.ActiveProcessName) ? "N/A" : d.ActiveProcessName)} | Browser: {d.IsBrowserDetected} | CDP: {d.CdpAvailable}");
        sb.AppendLine($"Title: {d.ActiveWindowTitle}");
        sb.AppendLine($"UIA: {d.UiaResultSummary}");
        sb.AppendLine($"OCR Attempted: {d.OcrAttempted} | Editor Detected: {d.EditorDetected} (Partial={d.EditorExtractionPartial})");
        sb.AppendLine($"Source: {d.SourceUsed} | Chars: {d.ExtractedCharCount}");
        if (!string.IsNullOrWhiteSpace(d.FailureReason))
        {
            sb.Append($"Note: {d.FailureReason}");
        }
        DiagnosticsSummary = sb.ToString().TrimEnd();
    }

    private void ClearTextContext()
    {
        AttachedCaptureText = string.Empty;
        AttachedCaptureSource = string.Empty;
        HasTextCaptureContext = false;
        HasCaptureWarning = false;
        CaptureWarningText = string.Empty;
    }

    private void ClearScreenshotAttachment()
    {
        _attachedScreenshotPng = null;
        AttachedScreenshotPreview = null;
        HasScreenshotAttachment = false;
        ScreenshotBoundsText = string.Empty;
    }

    private void SyncMessages()
    {
        var source = _chatEngine.Messages;
        Messages.Clear();
        foreach (var msg in source)
        {
            Messages.Add(new ChatMessageViewModel(msg));
        }
        ScrollToBottomRequested?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateSingleMessage(ChatMessage msg)
    {
        var existing = Messages.FirstOrDefault(m => m.Id == msg.Id);
        if (existing is not null)
        {
            existing.UpdateFrom(msg);
        }
        else
        {
            Messages.Add(new ChatMessageViewModel(msg));
        }
        ScrollToBottomRequested?.Invoke(this, EventArgs.Empty);
    }

    private static BitmapImage BytesToBitmap(byte[] png)
    {
        using var ms = new MemoryStream(png);
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }
}
