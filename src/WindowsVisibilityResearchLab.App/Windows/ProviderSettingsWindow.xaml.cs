using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.App.Windows;

public partial class ProviderSettingsWindow : Window
{
    private readonly IReadOnlyDictionary<string, ILLMProvider> _providers;
    private readonly ISettingsService _settingsService;
    private readonly ISecretStore _secretStore;
    private string _currentProviderId = string.Empty;

    public ProviderSettingsWindow(
        IEnumerable<ILLMProvider> providers,
        ISettingsService settingsService,
        ISecretStore secretStore)
    {
        _providers = providers.ToDictionary(p => p.ProviderId, StringComparer.OrdinalIgnoreCase);
        _settingsService = settingsService;
        _secretStore = secretStore;

        InitializeComponent();

        foreach (var id in _providers.Keys)
        {
            ProviderCombo.Items.Add(id);
        }

        var active = _settingsService.Current.Providers.ActiveProvider;
        ProviderCombo.SelectedItem = _providers.ContainsKey(active) ? active : ProviderCombo.Items[0];

        var hk = _settingsService.Current.Hotkeys;
        ToggleShortcutBox.Text = hk.ToggleOverlayShortcut;
        CompactShortcutBox.Text = hk.ToggleCompactModeShortcut;
        CaptureTextShortcutBox.Text = hk.RunCaptureShortcut;
        CaptureShotShortcutBox.Text = hk.CaptureScreenshotShortcut;
        ClearShortcutBox.Text = hk.ClearContextShortcut;
        CdpPortBox.Text = _settingsService.Current.Capture.CdpRemoteDebuggingPort.ToString(CultureInfo.InvariantCulture);
    }

    private async void ProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProviderCombo.SelectedItem is not string providerId)
        {
            return;
        }

        _currentProviderId = providerId;
        var profile = _settingsService.Current.Providers.GetOrCreateProfile(providerId);

        ModelCombo.Items.Clear();
        if (!string.IsNullOrWhiteSpace(profile.ModelId))
        {
            ModelCombo.Items.Add(profile.ModelId);
        }
        foreach (var m in profile.AvailableModels)
        {
            if (!ModelCombo.Items.Contains(m))
            {
                ModelCombo.Items.Add(m);
            }
        }
        ModelCombo.Text = profile.ModelId;
        BaseUrlBox.Text = string.IsNullOrWhiteSpace(profile.BaseUrl) && _providers.TryGetValue(providerId, out var p)
            ? p.DefaultBaseUrl
            : profile.BaseUrl;
        TemperatureBox.Text = profile.Temperature.ToString("0.##", CultureInfo.InvariantCulture);
        MaxTokensBox.Text = profile.MaxOutputTokens.ToString(CultureInfo.InvariantCulture);
        StreamingCheckBox.IsChecked = profile.StreamingEnabled;
        SystemPromptBox.Text = profile.SystemPrompt;

        OpenRouterPanel.Visibility = string.Equals(providerId, "OpenRouter", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
        RefererBox.Text = profile.HttpReferer ?? string.Empty;
        AppTitleBox.Text = profile.AppTitle ?? "Windows Visibility Research Lab";

        EphemeralCheckBox.IsChecked = _secretStore.IsEphemeral(providerId);
        var existingKey = await _secretStore.LoadSecretAsync(providerId);
        ApiKeyBox.Password = existingKey ?? string.Empty;
        StatusText.Text = string.IsNullOrWhiteSpace(existingKey)
            ? $"No API key stored for {providerId}."
            : $"API key loaded for {providerId} ({(_secretStore.IsEphemeral(providerId) ? "ephemeral" : "DPAPI encrypted")}).";
    }

    private async void ClearKey_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentProviderId)) return;
        await _secretStore.DeleteSecretAsync(_currentProviderId);
        ApiKeyBox.Clear();
        StatusText.Text = $"Cleared stored API key for {_currentProviderId}.";
    }

    private async void RefreshModels_Click(object sender, RoutedEventArgs e)
    {
        if (!_providers.TryGetValue(_currentProviderId, out var provider)) return;
        StatusText.Text = $"Fetching models from {provider.DisplayName}...";

        var key = !string.IsNullOrWhiteSpace(ApiKeyBox.Password)
            ? ApiKeyBox.Password
            : await _secretStore.LoadSecretAsync(_currentProviderId);

        var (ok, models, err) = await provider.ListModelsAsync(key, BaseUrlBox.Text.Trim());
        if (!ok)
        {
            StatusText.Text = err ?? "Failed to retrieve model list.";
            return;
        }

        var profile = _settingsService.Current.Providers.GetOrCreateProfile(_currentProviderId);
        profile.AvailableModels = models.Select(m => m.Id).Take(100).ToList();

        var currentText = ModelCombo.Text;
        ModelCombo.Items.Clear();
        foreach (var m in profile.AvailableModels)
        {
            ModelCombo.Items.Add(m);
        }
        ModelCombo.Text = currentText;
        StatusText.Text = $"Loaded {models.Count} models from {provider.DisplayName}.";
    }

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        if (!_providers.TryGetValue(_currentProviderId, out var provider)) return;
        StatusText.Text = $"Testing connection to {provider.DisplayName}...";

        var key = !string.IsNullOrWhiteSpace(ApiKeyBox.Password)
            ? ApiKeyBox.Password
            : await _secretStore.LoadSecretAsync(_currentProviderId);

        var req = new LlmRequest
        {
            ModelId = ModelCombo.Text.Trim(),
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Say OK" }],
            ApiKey = key,
            BaseUrl = BaseUrlBox.Text.Trim(),
            HttpReferer = RefererBox.Text.Trim(),
            AppTitle = AppTitleBox.Text.Trim()
        };

        var (ok, msg) = await provider.TestConnectionAsync(req);
        StatusText.Text = ok ? $"SUCCESS: {msg}" : $"FAILED: {msg}";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentProviderId))
        {
            return;
        }

        var profile = _settingsService.Current.Providers.GetOrCreateProfile(_currentProviderId);
        profile.ModelId = ModelCombo.Text.Trim();
        profile.BaseUrl = BaseUrlBox.Text.Trim();
        profile.Temperature = double.TryParse(TemperatureBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var temp)
            ? Math.Clamp(temp, 0.0, 2.0)
            : 0.7;
        profile.MaxOutputTokens = int.TryParse(MaxTokensBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxTok)
            ? Math.Clamp(maxTok, 1, 131072)
            : 2048;
        profile.StreamingEnabled = StreamingCheckBox.IsChecked ?? true;
        profile.SystemPrompt = SystemPromptBox.Text;
        profile.HttpReferer = string.IsNullOrWhiteSpace(RefererBox.Text) ? null : RefererBox.Text.Trim();
        profile.AppTitle = string.IsNullOrWhiteSpace(AppTitleBox.Text) ? null : AppTitleBox.Text.Trim();

        _settingsService.Current.Providers.ActiveProvider = _currentProviderId;
        _settingsService.Current.Hotkeys.ToggleOverlayShortcut = ToggleShortcutBox.Text.Trim();
        _settingsService.Current.Hotkeys.ToggleCompactModeShortcut = CompactShortcutBox.Text.Trim();
        _settingsService.Current.Hotkeys.RunCaptureShortcut = CaptureTextShortcutBox.Text.Trim();
        _settingsService.Current.Hotkeys.CaptureScreenshotShortcut = CaptureShotShortcutBox.Text.Trim();
        _settingsService.Current.Hotkeys.ClearContextShortcut = ClearShortcutBox.Text.Trim();
        if (int.TryParse(CdpPortBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port > 0 && port <= 65535)
        {
            _settingsService.Current.Capture.CdpRemoteDebuggingPort = port;
        }

        if (!string.IsNullOrWhiteSpace(ApiKeyBox.Password))
        {
            await _secretStore.SaveSecretAsync(_currentProviderId, ApiKeyBox.Password, EphemeralCheckBox.IsChecked ?? false);
        }

        await _settingsService.SaveAsync();
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
