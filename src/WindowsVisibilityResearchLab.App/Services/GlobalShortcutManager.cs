using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Windows.Services;

namespace WindowsVisibilityResearchLab.App.Services;

public sealed class GlobalShortcutManager : IDisposable
{
    private const int IdToggleOverlay = 9001;
    private const int IdToggleCompact = 9002;
    private const int IdCaptureText = 9003;
    private const int IdCaptureScreenshot = 9004;
    private const int IdClearContext = 9005;

    private readonly RegisterHotKeyBackend _registerBackend;
    private readonly RawInputHotkeyBackend _rawInputBackend;
    private readonly ISettingsService _settingsService;
    private readonly ILabLogger _logger;
    private readonly Dictionary<int, string> _boundActions = new();
    private nint _hwnd;
    private IHotkeyBackend? _activeBackend;

    public GlobalShortcutManager(
        RegisterHotKeyBackend registerBackend,
        RawInputHotkeyBackend rawInputBackend,
        ISettingsService settingsService,
        ILabLogger logger)
    {
        _registerBackend = registerBackend;
        _rawInputBackend = rawInputBackend;
        _settingsService = settingsService;
        _logger = logger;

        _registerBackend.HotkeyTriggered += OnHotkeyTriggered;
        _rawInputBackend.HotkeyTriggered += OnHotkeyTriggered;
    }

    public event EventHandler? ToggleOverlayRequested;
    public event EventHandler? ToggleCompactModeRequested;
    public event EventHandler? CaptureTextRequested;
    public event EventHandler? CaptureScreenshotRequested;
    public event EventHandler? ClearContextRequested;

    public IReadOnlyList<string> RegistrationWarnings { get; private set; } = [];

    public void RegisterAll(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        UnregisterAll();
        _hwnd = hwnd;

        var hk = _settingsService.Current.Hotkeys;
        _activeBackend = hk.PreferredBackend == HotkeyBackendType.RawInput
            ? _rawInputBackend
            : _registerBackend;

        var bindings = new (int Id, string ActionName, string Gesture)[]
        {
            (IdToggleOverlay, "ToggleOverlay", hk.ToggleOverlayShortcut),
            (IdToggleCompact, "ToggleCompactMode", hk.ToggleCompactModeShortcut),
            (IdCaptureText, "CaptureText", hk.RunCaptureShortcut),
            (IdCaptureScreenshot, "CaptureScreenshot", hk.CaptureScreenshotShortcut),
            (IdClearContext, "ClearContext", hk.ClearContextShortcut)
        };

        var warnings = new List<string>();
        var seenGestures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (id, actionName, gesture) in bindings)
        {
            if (string.IsNullOrWhiteSpace(gesture))
            {
                continue;
            }

            if (!seenGestures.Add(gesture.Trim()))
            {
                warnings.Add($"Duplicate shortcut '{gesture}' skipped for {actionName}.");
                continue;
            }

            var status = _activeBackend.Register(id, gesture, _hwnd);
            if (status.IsRegistered)
            {
                _boundActions[id] = gesture;
                _logger.Log(LogLevelEntry.Information, "GlobalShortcutManager", "Registered",
                    $"Registered global shortcut {gesture} -> {actionName} ({_activeBackend.BackendType}).");
            }
            else
            {
                var warn = $"Shortcut '{gesture}' ({actionName}) failed: {status.StatusMessage}";
                warnings.Add(warn);
                _logger.Log(LogLevelEntry.Warning, "GlobalShortcutManager", "RegisterConflict", warn);
            }
        }

        RegistrationWarnings = warnings;
    }

    public void UnregisterAll()
    {
        if (_hwnd != nint.Zero)
        {
            _registerBackend.UnregisterAll(_hwnd);
            _rawInputBackend.UnregisterAll(_hwnd);
        }
        _boundActions.Clear();
    }

    private void OnHotkeyTriggered(object? sender, HotkeyEventDto e)
    {
        if (_activeBackend is null || e.Backend != _activeBackend.BackendType)
        {
            return;
        }

        foreach (var kv in _boundActions)
        {
            if (string.Equals(kv.Value, e.Gesture, StringComparison.OrdinalIgnoreCase))
            {
                switch (kv.Key)
                {
                    case IdToggleOverlay:
                        ToggleOverlayRequested?.Invoke(this, EventArgs.Empty);
                        break;
                    case IdToggleCompact:
                        ToggleCompactModeRequested?.Invoke(this, EventArgs.Empty);
                        break;
                    case IdCaptureText:
                        CaptureTextRequested?.Invoke(this, EventArgs.Empty);
                        break;
                    case IdCaptureScreenshot:
                        CaptureScreenshotRequested?.Invoke(this, EventArgs.Empty);
                        break;
                    case IdClearContext:
                        ClearContextRequested?.Invoke(this, EventArgs.Empty);
                        break;
                }
                break;
            }
        }
    }

    public void Dispose()
    {
        UnregisterAll();
        _registerBackend.HotkeyTriggered -= OnHotkeyTriggered;
        _rawInputBackend.HotkeyTriggered -= OnHotkeyTriggered;
    }
}
