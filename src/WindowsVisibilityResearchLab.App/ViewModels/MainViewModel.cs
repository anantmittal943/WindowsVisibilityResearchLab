using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using WindowsVisibilityResearchLab.App.Windows;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Experiments;
using WindowsVisibilityResearchLab.Infrastructure;
using WindowsVisibilityResearchLab.Windows.Services;

namespace WindowsVisibilityResearchLab.App.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly IServiceProvider _services;
    private readonly LabPaths _paths;
    private readonly ILabLogger _logger;
    private readonly ISettingsService _settingsService;
    private readonly ISecretStore _secretStore;
    private readonly IReportService _reportService;
    private readonly IExperimentRunner _runner;
    private readonly IEnvironmentInfoService _envService;
    private readonly IWindowBehaviorService _windowService;
    private readonly RegisterHotKeyBackend _registerHotKeyBackend;
    private readonly RawInputHotkeyBackend _rawInputBackend;
    private readonly IProcessInspectorService _processInspector;
    private readonly ISecurityObservabilityService _securityService;
    private readonly IPackagingInspectorService _packagingService;
    private readonly ITextCaptureService _textCaptureService;
    private readonly ICdpService _cdpService;
    private readonly IScreenshotBackendService _screenshotBackendService;

    private OverlayWindow? _overlayWindow;
    private ControlledSampleWindow? _behaviorSampleWindow;
    private nint _mainHwnd;

    private int _selectedPageIndex;
    private EnvironmentSnapshot _environment = new();
    private string _experimentStatusText = "Idle";
    private ExperimentResult? _latestResult;
    private BitmapImage? _capturedPreview;

    // Overlay Lab state
    private double _overlayOpacity = 0.92;
    private double _overlayWidth = 420;
    private double _overlayHeight = 260;
    private double _overlayLeft = 120;
    private double _overlayTop = 120;
    private bool _overlayTopmost = true;
    private bool _overlayNonActivating;
    private bool _overlayResizeHandles = true;
    private int _overlayMonitorIndex;

    // Screen Capture Lab state
    private DisplayAffinityMode _selectedAffinity = DisplayAffinityMode.ExcludeFromCapture;
    private CaptureMethod _selectedCaptureMethod = CaptureMethod.DesktopBitBlt;
    private string _captureComparisonSummary = "Run an experiment to compare expected vs observed visibility.";

    // Window Behavior Lab state
    private string _windowStyleReport = "Open or update the controlled sample window to inspect live Win32 flags.";

    // Hotkey Lab state
    private string _hotkeyGesture = "Ctrl+Alt+Space";
    private HotkeyBackendType _selectedHotkeyBackend = HotkeyBackendType.RegisterHotKey;
    private string _hotkeyStatusMessage = "Ready.";

    // Process Metadata Lab state
    private ProcessMetadataDto? _inspectedProcess;
    private ProcessMetadataDto? _baselineBroker;
    private string _processSearchText = string.Empty;

    // Security & DPAPI state
    private SecurityObservabilityDto? _securitySnapshot;
    private string _selectedProvider = "Groq";
    private bool _ephemeralSecretMode;
    private string _dpapiStatusMessage = "No secret loaded.";

    // Logs filter state
    private string _logSearchText = string.Empty;
    private string _selectedLogLevelFilter = "All";
    private string _reportStatusMessage = string.Empty;

    // Capture Testing Lab state
    private string _labTextPreview = "Run any text capture method to inspect extracted output.";
    private BitmapImage? _labImagePreview;
    private byte[]? _labLastImagePng;
    private string _labCaptureStatus = "Ready to test capture backends.";

    public MainViewModel(
        IServiceProvider services,
        LabPaths paths,
        ILabLogger logger,
        ISettingsService settingsService,
        ISecretStore secretStore,
        IReportService reportService,
        IExperimentRunner runner,
        IEnvironmentInfoService envService,
        IWindowBehaviorService windowService,
        RegisterHotKeyBackend registerHotKeyBackend,
        RawInputHotkeyBackend rawInputBackend,
        IProcessInspectorService processInspector,
        ISecurityObservabilityService securityService,
        IPackagingInspectorService packagingService,
        ITextCaptureService textCaptureService,
        ICdpService cdpService,
        IScreenshotBackendService screenshotBackendService)
    {
        _services = services;
        _paths = paths;
        _logger = logger;
        _settingsService = settingsService;
        _secretStore = secretStore;
        _reportService = reportService;
        _runner = runner;
        _envService = envService;
        _windowService = windowService;
        _registerHotKeyBackend = registerHotKeyBackend;
        _rawInputBackend = rawInputBackend;
        _processInspector = processInspector;
        _securityService = securityService;
        _packagingService = packagingService;
        _textCaptureService = textCaptureService;
        _cdpService = cdpService;
        _screenshotBackendService = screenshotBackendService;

        _logger.LogAdded += OnLogAdded;
        _runner.StatusChanged += (_, args) =>
        {
            Application.Current?.Dispatcher.InvokeAsync(() =>
                ExperimentStatusText = $"{args.ExperimentId}: {args.Status}");
        };
        _runner.ExperimentCompleted += (_, result) =>
        {
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                LatestResult = result;
                ExperimentHistory.Insert(0, result);
                if (result.CapturedImagePng is not null)
                {
                    CapturedPreview = BytesToBitmapImage(result.CapturedImagePng);
                }
            });
        };

        _registerHotKeyBackend.HotkeyTriggered += OnHotkeyTriggered;
        _rawInputBackend.HotkeyTriggered += OnHotkeyTriggered;

        InitializeCommands();
        RefreshEnvironment();
        LoadSettingsIntoViewModel();
        RefreshLogs();
    }

    public ObservableCollection<string> NavigationItems { get; } =
    [
        "1. Dashboard",
        "2. Overlay Lab",
        "3. Screen Capture Lab",
        "4. Window Behavior Lab",
        "5. Hotkey Lab",
        "6. Process Metadata Lab",
        "7. .NET Packaging Lab",
        "8. Security Observability",
        "9. Settings & DPAPI",
        "10. Logs and Reports",
        "11. Capture Testing Lab"
    ];

    public ObservableCollection<CaptureAttemptReport> CaptureAttempts { get; } = [];

    public ObservableCollection<MonitorInfoDto> Monitors { get; } = [];
    public ObservableCollection<ExperimentResult> ExperimentHistory { get; } = [];
    public ObservableCollection<StructuredLogEntry> FilteredLogs { get; } = [];
    public ObservableCollection<HotkeyRegistrationStatus> ActiveHotkeys { get; } = [];
    public ObservableCollection<HotkeyEventDto> HotkeyEvents { get; } = [];
    public ObservableCollection<ProcessMetadataDto> Processes { get; } = [];
    public ObservableCollection<PackagingProfileResult> PackagingProfiles { get; } = [];
    public ObservableCollection<ObservabilityChecklistItem> SecurityChecklist { get; } = [];

    public Array AffinityModes => Enum.GetValues<DisplayAffinityMode>();
    public Array CaptureMethods => Enum.GetValues<CaptureMethod>();
    public Array HotkeyBackends => Enum.GetValues<HotkeyBackendType>();
    public string[] LogLevelFilters { get; } = ["All", "Information", "Warning", "Error", "Debug"];
    public string[] Providers { get; } = ["OpenRouter", "NVIDIA", "Groq", "Gemini"];

    public int SelectedPageIndex { get => _selectedPageIndex; set => SetProperty(ref _selectedPageIndex, value); }
    public EnvironmentSnapshot EnvironmentInfo { get => _environment; set => SetProperty(ref _environment, value); }
    public string ExperimentStatusText { get => _experimentStatusText; set => SetProperty(ref _experimentStatusText, value); }
    public ExperimentResult? LatestResult { get => _latestResult; set => SetProperty(ref _latestResult, value); }
    public BitmapImage? CapturedPreview { get => _capturedPreview; set => SetProperty(ref _capturedPreview, value); }

    public double OverlayOpacity { get => _overlayOpacity; set => SetProperty(ref _overlayOpacity, value); }
    public double OverlayWidth { get => _overlayWidth; set => SetProperty(ref _overlayWidth, value); }
    public double OverlayHeight { get => _overlayHeight; set => SetProperty(ref _overlayHeight, value); }
    public double OverlayLeft { get => _overlayLeft; set => SetProperty(ref _overlayLeft, value); }
    public double OverlayTop { get => _overlayTop; set => SetProperty(ref _overlayTop, value); }
    public bool OverlayTopmost { get => _overlayTopmost; set => SetProperty(ref _overlayTopmost, value); }
    public bool OverlayNonActivating { get => _overlayNonActivating; set => SetProperty(ref _overlayNonActivating, value); }
    public bool OverlayResizeHandles { get => _overlayResizeHandles; set => SetProperty(ref _overlayResizeHandles, value); }
    public int OverlayMonitorIndex { get => _overlayMonitorIndex; set => SetProperty(ref _overlayMonitorIndex, value); }

    public DisplayAffinityMode SelectedAffinity { get => _selectedAffinity; set => SetProperty(ref _selectedAffinity, value); }
    public CaptureMethod SelectedCaptureMethod { get => _selectedCaptureMethod; set => SetProperty(ref _selectedCaptureMethod, value); }
    public string CaptureComparisonSummary { get => _captureComparisonSummary; set => SetProperty(ref _captureComparisonSummary, value); }

    public string WindowStyleReport { get => _windowStyleReport; set => SetProperty(ref _windowStyleReport, value); }

    public string HotkeyGesture { get => _hotkeyGesture; set => SetProperty(ref _hotkeyGesture, value); }
    public HotkeyBackendType SelectedHotkeyBackend { get => _selectedHotkeyBackend; set => SetProperty(ref _selectedHotkeyBackend, value); }
    public string HotkeyStatusMessage { get => _hotkeyStatusMessage; set => SetProperty(ref _hotkeyStatusMessage, value); }

    public ProcessMetadataDto? InspectedProcess { get => _inspectedProcess; set => SetProperty(ref _inspectedProcess, value); }
    public ProcessMetadataDto? BaselineBroker { get => _baselineBroker; set => SetProperty(ref _baselineBroker, value); }
    public string ProcessSearchText
    {
        get => _processSearchText;
        set
        {
            if (SetProperty(ref _processSearchText, value))
            {
                RefreshProcesses();
            }
        }
    }

    public SecurityObservabilityDto? SecuritySnapshot { get => _securitySnapshot; set => SetProperty(ref _securitySnapshot, value); }
    public string SelectedProvider { get => _selectedProvider; set => SetProperty(ref _selectedProvider, value); }
    public bool EphemeralSecretMode { get => _ephemeralSecretMode; set => SetProperty(ref _ephemeralSecretMode, value); }
    public string DpapiStatusMessage { get => _dpapiStatusMessage; set => SetProperty(ref _dpapiStatusMessage, value); }

    public string LogSearchText
    {
        get => _logSearchText;
        set { if (SetProperty(ref _logSearchText, value)) RefreshLogs(); }
    }
    public string SelectedLogLevelFilter
    {
        get => _selectedLogLevelFilter;
        set { if (SetProperty(ref _selectedLogLevelFilter, value)) RefreshLogs(); }
    }
    public string ReportStatusMessage { get => _reportStatusMessage; set => SetProperty(ref _reportStatusMessage, value); }
    public string LabTextPreview { get => _labTextPreview; set => SetProperty(ref _labTextPreview, value); }
    public BitmapImage? LabImagePreview { get => _labImagePreview; set => SetProperty(ref _labImagePreview, value); }
    public string LabCaptureStatus { get => _labCaptureStatus; set => SetProperty(ref _labCaptureStatus, value); }

    // Commands
    public RelayCommand RefreshEnvironmentCommand { get; private set; } = null!;
    public RelayCommand ShowOverlayCommand { get; private set; } = null!;
    public RelayCommand HideOverlayCommand { get; private set; } = null!;
    public RelayCommand MinimizeOverlayCommand { get; private set; } = null!;
    public RelayCommand RestoreOverlayCommand { get; private set; } = null!;
    public AsyncRelayCommand ApplyAndSaveOverlayCommand { get; private set; } = null!;

    public AsyncRelayCommand RunNormalCaptureCommand { get; private set; } = null!;
    public AsyncRelayCommand RunAffinityCaptureCommand { get; private set; } = null!;
    public AsyncRelayCommand RunCaptureCompatibilityCommand { get; private set; } = null!;
    public AsyncRelayCommand CancelExperimentCommand { get; private set; } = null!;

    public RelayCommand OpenBehaviorSampleWindowCommand { get; private set; } = null!;
    public RelayCommand CloseBehaviorSampleWindowCommand { get; private set; } = null!;
    public RelayCommand ToggleStyleCommand { get; private set; } = null!;
    public RelayCommand ResetBehaviorSampleWindowCommand { get; private set; } = null!;

    public RelayCommand RegisterHotkeyCommand { get; private set; } = null!;
    public RelayCommand UnregisterAllHotkeysCommand { get; private set; } = null!;

    public RelayCommand RefreshProcessesCommand { get; private set; } = null!;
    public RelayCommand InspectSelectedProcessCommand { get; private set; } = null!;
    public RelayCommand InspectSystemRuntimeBrokerCommand { get; private set; } = null!;

    public AsyncRelayCommand RunPackagingComparisonCommand { get; private set; } = null!;
    public AsyncRelayCommand RunSecurityAuditCommand { get; private set; } = null!;
    public AsyncRelayCommand ExportSecurityReportJsonCommand { get; private set; } = null!;
    public AsyncRelayCommand ExportSecurityReportMdCommand { get; private set; } = null!;

    public AsyncRelayCommand SaveSettingsCommand { get; private set; } = null!;
    public AsyncRelayCommand ResetSettingsCommand { get; private set; } = null!;

    public RelayCommand ClearLogsCommand { get; private set; } = null!;
    public AsyncRelayCommand ExportLogsJsonCommand { get; private set; } = null!;
    public AsyncRelayCommand ExportLogsMdCommand { get; private set; } = null!;
    public AsyncRelayCommand ExportLatestReportJsonCommand { get; private set; } = null!;
    public AsyncRelayCommand ExportLatestReportMdCommand { get; private set; } = null!;

    public AsyncRelayCommand TestCdpConnectionCommand { get; private set; } = null!;
    public RelayCommand LaunchCdpChromeCommand { get; private set; } = null!;
    public AsyncRelayCommand TestTextBackendCommand { get; private set; } = null!;
    public AsyncRelayCommand TestScreenshotBackendCommand { get; private set; } = null!;
    public AsyncRelayCommand ExportCaptureDiagnosticsCommand { get; private set; } = null!;

    public void SetMainWindowHandle(nint hwnd)
    {
        _mainHwnd = hwnd;
    }

    public async Task SaveSecretAsync(string secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            DpapiStatusMessage = "Secret cannot be empty.";
            return;
        }

        await _secretStore.SaveSecretAsync(SelectedProvider, secret, EphemeralSecretMode);
        DpapiStatusMessage = EphemeralSecretMode
            ? $"Stored ephemeral in-memory secret for '{SelectedProvider}' (session only)."
            : $"Encrypted and saved secret for '{SelectedProvider}' using DPAPI CurrentUser.";
    }

    public async Task LoadSecretStatusAsync()
    {
        var loaded = await _secretStore.LoadSecretAsync(SelectedProvider);
        if (loaded is null)
        {
            DpapiStatusMessage = $"No secret stored for '{SelectedProvider}'.";
            return;
        }

        var masked = loaded.Length <= 4 ? "****" : $"{loaded[..2]}***{loaded[^2..]} (length {loaded.Length})";
        DpapiStatusMessage = _secretStore.IsEphemeral(SelectedProvider)
            ? $"Ephemeral secret present for '{SelectedProvider}': {masked}"
            : $"DPAPI secret decrypted for '{SelectedProvider}': {masked}";
    }

    public async Task DeleteSecretAsync()
    {
        await _secretStore.DeleteSecretAsync(SelectedProvider);
        DpapiStatusMessage = $"Deleted secret for '{SelectedProvider}'.";
    }

    private void InitializeCommands()
    {
        RefreshEnvironmentCommand = new RelayCommand(_ => RefreshEnvironment());
        ShowOverlayCommand = new RelayCommand(_ => ShowOverlay());
        HideOverlayCommand = new RelayCommand(_ => _overlayWindow?.Hide());
        MinimizeOverlayCommand = new RelayCommand(_ => { if (_overlayWindow is not null) _overlayWindow.WindowState = WindowState.Minimized; });
        RestoreOverlayCommand = new RelayCommand(_ =>
        {
            if (_overlayWindow is not null)
            {
                _overlayWindow.Show();
                _overlayWindow.WindowState = WindowState.Normal;
            }
        });
        ApplyAndSaveOverlayCommand = new AsyncRelayCommand(async _ =>
        {
            ApplyOverlayToSettings();
            await _settingsService.SaveAsync();
            if (_services.GetService(typeof(OverlayWindow)) is OverlayWindow overlay)
            {
                _overlayWindow = overlay;
                _overlayWindow.RefreshFromSettings();
            }
            _logger.Log(LogLevelEntry.Information, "OverlayLab", "SettingsSaved", "Overlay settings applied and saved.");
        });

        RunNormalCaptureCommand = new AsyncRelayCommand(async _ =>
        {
            var exp = (DisplayAffinityExperiment)_services.GetService(typeof(DisplayAffinityExperiment))!;
            var p = new ExperimentParameters();
            p.Values["Affinity"] = DisplayAffinityMode.None;
            p.Values["CaptureMethod"] = SelectedCaptureMethod;
            var res = await _runner.RunExperimentAsync(exp, p);
            CaptureComparisonSummary = res.Summary;
        });

        RunAffinityCaptureCommand = new AsyncRelayCommand(async _ =>
        {
            var exp = (DisplayAffinityExperiment)_services.GetService(typeof(DisplayAffinityExperiment))!;
            var p = new ExperimentParameters();
            p.Values["Affinity"] = SelectedAffinity;
            p.Values["CaptureMethod"] = SelectedCaptureMethod;
            var res = await _runner.RunExperimentAsync(exp, p);
            CaptureComparisonSummary = res.Summary;
        });

        RunCaptureCompatibilityCommand = new AsyncRelayCommand(async _ =>
        {
            var exp = (CaptureCompatibilityExperiment)_services.GetService(typeof(CaptureCompatibilityExperiment))!;
            var p = new ExperimentParameters();
            p.Values["Affinity"] = SelectedAffinity;
            var res = await _runner.RunExperimentAsync(exp, p);
            CaptureComparisonSummary = string.Join("\n", res.ObservedResults.Select(kv => $"{kv.Key}: {kv.Value}"));
        });

        CancelExperimentCommand = new AsyncRelayCommand(_ => _runner.CancelCurrentAsync());

        OpenBehaviorSampleWindowCommand = new RelayCommand(_ => OpenBehaviorSampleWindow());
        CloseBehaviorSampleWindowCommand = new RelayCommand(_ =>
        {
            _behaviorSampleWindow?.Close();
            _behaviorSampleWindow = null;
            WindowStyleReport = "Sample window closed.";
        });
        ToggleStyleCommand = new RelayCommand(param => ToggleSampleWindowStyle(param?.ToString() ?? string.Empty));
        ResetBehaviorSampleWindowCommand = new RelayCommand(_ =>
        {
            if (_behaviorSampleWindow is null) return;
            var snap = _windowService.ResetToNormal(_behaviorSampleWindow.EnsureHandle());
            UpdateWindowStyleReport(snap, "Reset to normal");
        });

        RegisterHotkeyCommand = new RelayCommand(_ => RegisterCurrentHotkey());
        UnregisterAllHotkeysCommand = new RelayCommand(_ => UnregisterAllHotkeys());

        RefreshProcessesCommand = new RelayCommand(_ => RefreshProcesses());
        InspectSelectedProcessCommand = new RelayCommand(p =>
        {
            if (p is ProcessMetadataDto dto && dto.Pid > 0)
            {
                InspectedProcess = _processInspector.InspectProcessById(dto.Pid);
            }
        });
        InspectSystemRuntimeBrokerCommand = new RelayCommand(_ =>
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "RuntimeBroker.exe");
            BaselineBroker = _processInspector.InspectFile(path);
            _logger.Log(LogLevelEntry.Information, "ProcessMetadataLab", "InspectBaseline", $"Inspected {path}.");
        });

        RunPackagingComparisonCommand = new AsyncRelayCommand(async _ =>
        {
            var list = await _packagingService.RunPackagingComparisonAsync(_paths.PackagingWorkspaceDirectory);
            PackagingProfiles.Clear();
            foreach (var item in list)
            {
                PackagingProfiles.Add(item);
            }
            _logger.Log(LogLevelEntry.Information, "PackagingLab", "Completed", $"Measured {list.Count} packaging profiles.");
        });

        RunSecurityAuditCommand = new AsyncRelayCommand(async _ =>
        {
            var exp = (SecurityObservabilityExperiment)_services.GetService(typeof(SecurityObservabilityExperiment))!;
            _ = await _runner.RunExperimentAsync(exp);
            SecuritySnapshot = _securityService.CollectSnapshot(AppContext.BaseDirectory);
            SecurityChecklist.Clear();
            foreach (var item in SecuritySnapshot.Checklist)
            {
                SecurityChecklist.Add(item);
            }
        });

        ExportSecurityReportJsonCommand = new AsyncRelayCommand(_ => ExportLatestResultAsync(isJson: true));
        ExportSecurityReportMdCommand = new AsyncRelayCommand(_ => ExportLatestResultAsync(isJson: false));

        SaveSettingsCommand = new AsyncRelayCommand(async _ =>
        {
            ApplyOverlayToSettings();
            await _settingsService.SaveAsync();
            ReportStatusMessage = $"Settings saved to {_settingsService.SettingsFilePath}";
        });
        ResetSettingsCommand = new AsyncRelayCommand(async _ =>
        {
            await _settingsService.ResetToDefaultsAsync();
            LoadSettingsIntoViewModel();
            ReportStatusMessage = "Settings reset to defaults.";
        });

        ClearLogsCommand = new RelayCommand(_ =>
        {
            _logger.Clear();
            FilteredLogs.Clear();
        });
        ExportLogsJsonCommand = new AsyncRelayCommand(_ => ExportLogsAsync(isJson: true));
        ExportLogsMdCommand = new AsyncRelayCommand(_ => ExportLogsAsync(isJson: false));
        ExportLatestReportJsonCommand = new AsyncRelayCommand(_ => ExportLatestResultAsync(isJson: true));
        ExportLatestReportMdCommand = new AsyncRelayCommand(_ => ExportLatestResultAsync(isJson: false));

        TestCdpConnectionCommand = new AsyncRelayCommand(async _ =>
        {
            int port = _settingsService.Current.Capture.CdpRemoteDebuggingPort;
            var (avail, ver, err) = await _cdpService.CheckVersionAsync(port);
            LabCaptureStatus = avail ? $"CDP Connected on 127.0.0.1:{port}: {ver}" : (err ?? "CDP unavailable");
        });

        LaunchCdpChromeCommand = new RelayCommand(_ =>
        {
            var (_, msg) = _cdpService.LaunchDedicatedChrome(_settingsService.Current.Capture.CdpRemoteDebuggingPort);
            LabCaptureStatus = msg;
        });

        TestTextBackendCommand = new AsyncRelayCommand(async p =>
        {
            if (!Enum.TryParse<TextCaptureBackendKind>(p?.ToString(), out var kind)) return;
            LabCaptureStatus = $"Testing text capture backend: {kind}...";
            var res = await _textCaptureService.CaptureAsync(_mainHwnd, preferredBackend: kind);
            var d = res.Diagnostics;
            LabTextPreview = res.Success ? res.Text : $"[{res.SourceDescription}]";
            LabCaptureStatus = $"{kind}: {(res.Success ? "Success" : "Failed")} ({d.ExtractedCharCount} chars, {d.DurationMs} ms)";
            CaptureAttempts.Insert(0, new CaptureAttemptReport
            {
                Method = kind.ToString(),
                Browser = d.IsBrowserDetected ? d.ActiveProcessName : "Unknown",
                ActiveProcess = d.ActiveProcessName,
                ActiveWindow = d.ActiveWindowTitle,
                PageUrl = d.PageUrl,
                PageTitle = d.PageTitle,
                ExtractedCharacters = d.ExtractedCharCount,
                DurationMs = d.DurationMs,
                Result = res.Success ? (res.IsPartial ? "Partial" : "Success") : "Failed",
                Error = res.Success ? string.Empty : d.FailureReason,
                TextPreview = LabTextPreview
            });
        });

        TestScreenshotBackendCommand = new AsyncRelayCommand(async p =>
        {
            if (!Enum.TryParse<ScreenshotBackendKind>(p?.ToString(), out var kind)) return;
            LabCaptureStatus = $"Testing screenshot backend: {kind}...";
            await Task.Delay(150);
            var res = await _screenshotBackendService.CaptureAsync(kind, ScreenshotCaptureMode.ActiveWindow, _mainHwnd);
            if (res.ImagePng is not null)
            {
                _labLastImagePng = res.ImagePng;
                LabImagePreview = BytesToBitmapImage(res.ImagePng);
            }
            LabCaptureStatus = $"{kind}: {(res.Success ? "Success" : "Failed")} ({res.Width}x{res.Height}, {res.DurationMs} ms) — {res.ErrorMessage ?? res.Notes}";
            CaptureAttempts.Insert(0, new CaptureAttemptReport
            {
                Method = kind.ToString(),
                ActiveWindow = res.TargetTitle,
                ScreenshotDimensions = $"{res.Width}x{res.Height}",
                DurationMs = res.DurationMs,
                Result = res.Success ? "Success" : "Failed",
                Error = res.ErrorMessage ?? string.Empty
            });
        });

        ExportCaptureDiagnosticsCommand = new AsyncRelayCommand(async _ =>
        {
            var path = Path.Combine(_reportService.ReportsDirectory, $"capture-lab-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.json");
            var json = System.Text.Json.JsonSerializer.Serialize(CaptureAttempts.ToList(), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(path, json);
            if (_labLastImagePng is not null)
            {
                await File.WriteAllBytesAsync(Path.ChangeExtension(path, ".png"), _labLastImagePng);
            }
            LabCaptureStatus = $"Exported capture diagnostics to {path}";
        });
    }

    private void RefreshEnvironment()
    {
        EnvironmentInfo = _envService.GetSnapshot(ExperimentResult.CurrentAppVersion);
        Monitors.Clear();
        foreach (var mon in _envService.GetMonitors())
        {
            Monitors.Add(mon);
        }
    }

    private void LoadSettingsIntoViewModel()
    {
        var ov = _settingsService.Current.Overlay;
        OverlayOpacity = ov.Opacity;
        OverlayWidth = ov.Width;
        OverlayHeight = ov.Height;
        OverlayLeft = ov.Left;
        OverlayTop = ov.Top;
        OverlayTopmost = ov.Topmost;
        OverlayNonActivating = ov.NonActivating;
        OverlayResizeHandles = ov.ShowResizeHandles;
        OverlayMonitorIndex = ov.TargetMonitorIndex;
        HotkeyGesture = _settingsService.Current.Hotkeys.ToggleOverlayShortcut;
        SelectedHotkeyBackend = _settingsService.Current.Hotkeys.PreferredBackend;
        SelectedAffinity = _settingsService.Current.Capture.DefaultAffinity;
        SelectedCaptureMethod = _settingsService.Current.Capture.PreferredCaptureMethod;
        EphemeralSecretMode = _settingsService.Current.Providers.EphemeralModeDefault;
    }

    private void ApplyOverlayToSettings()
    {
        var ov = _settingsService.Current.Overlay;
        ov.Opacity = OverlayOpacity;
        ov.Width = OverlayWidth;
        ov.Height = OverlayHeight;
        ov.Left = OverlayLeft;
        ov.Top = OverlayTop;
        ov.Topmost = OverlayTopmost;
        ov.NonActivating = OverlayNonActivating;
        ov.ShowResizeHandles = OverlayResizeHandles;
        ov.TargetMonitorIndex = OverlayMonitorIndex;
    }

    private void ShowOverlay()
    {
        ApplyOverlayToSettings();
        if (_services.GetService(typeof(OverlayWindow)) is OverlayWindow overlay)
        {
            _overlayWindow = overlay;
            _overlayWindow.RefreshFromSettings();
            _overlayWindow.Show();
            _overlayWindow.Activate();
            _logger.Log(LogLevelEntry.Information, "OverlayLab", "ShowOverlay", "Overlay window shown.");
        }
    }

    private void OpenBehaviorSampleWindow()
    {
        if (_behaviorSampleWindow is null || !_behaviorSampleWindow.IsLoaded)
        {
            _behaviorSampleWindow = new ControlledSampleWindow("Window Behavior Lab — Sample Window");
            _behaviorSampleWindow.Closed += (_, _) => _behaviorSampleWindow = null;
        }
        _behaviorSampleWindow.Show();
        var snap = _windowService.GetSnapshot(_behaviorSampleWindow.EnsureHandle());
        UpdateWindowStyleReport(snap, "Opened sample window");
    }

    private void ToggleSampleWindowStyle(string styleName)
    {
        if (_behaviorSampleWindow is null || !_behaviorSampleWindow.IsLoaded)
        {
            OpenBehaviorSampleWindow();
        }

        var hwnd = _behaviorSampleWindow!.EnsureHandle();
        var current = _windowService.GetSnapshot(hwnd);
        WindowStyleSnapshot updated = styleName switch
        {
            "WS_EX_TOPMOST" => _windowService.SetTopmost(hwnd, !current.IsTopmost),
            "WS_EX_TOOLWINDOW" => _windowService.ApplyExtendedStyle(hwnd, 0x00000080, !current.IsToolWindow),
            "WS_EX_NOACTIVATE" => _windowService.ApplyExtendedStyle(hwnd, 0x08000000, !current.IsNoActivate),
            "WS_EX_LAYERED" => _windowService.ApplyExtendedStyle(hwnd, 0x00080000, !current.IsLayered),
            _ => current
        };

        UpdateWindowStyleReport(updated, $"Toggled {styleName}");
        _logger.Log(LogLevelEntry.Information, "WindowBehaviorLab", "ToggleStyle", $"Toggled {styleName}. ExStyle=0x{updated.ExtendedStyleFlags:X8}");
    }

    private void UpdateWindowStyleReport(WindowStyleSnapshot snap, string action)
    {
        _behaviorSampleWindow?.UpdateStatusText($"{action}\nExStyle: 0x{snap.ExtendedStyleFlags:X8} | Topmost={snap.IsTopmost}");
        WindowStyleReport =
            $"Action: {action}\n" +
            $"HWND: 0x{snap.WindowHandle.ToInt64():X}\n" +
            $"GWL_STYLE: 0x{snap.StyleFlags:X8}\n" +
            $"GWL_EXSTYLE: 0x{snap.ExtendedStyleFlags:X8}\n" +
            $"WS_EX_TOPMOST: {snap.IsTopmost}\n" +
            $"WS_EX_TOOLWINDOW: {snap.IsToolWindow}\n" +
            $"WS_EX_NOACTIVATE: {snap.IsNoActivate}\n" +
            $"WS_EX_LAYERED: {snap.IsLayered}\n" +
            $"LastWin32Error: {snap.LastWin32Error} {snap.ErrorMessage}";
    }

    private void RegisterCurrentHotkey()
    {
        if (_mainHwnd == nint.Zero)
        {
            HotkeyStatusMessage = "Main window handle not initialized.";
            return;
        }

        IHotkeyBackend backend = SelectedHotkeyBackend == HotkeyBackendType.RegisterHotKey
            ? _registerHotKeyBackend
            : _rawInputBackend;

        int id = ActiveHotkeys.Count + 100;
        var status = backend.Register(id, HotkeyGesture, _mainHwnd);
        HotkeyStatusMessage = status.StatusMessage;
        RefreshActiveHotkeys();
        _logger.Log(status.IsRegistered ? LogLevelEntry.Information : LogLevelEntry.Warning,
            "HotkeyLab", "Register", $"{status.Backend} '{status.Gesture}': {status.StatusMessage}");
    }

    private void UnregisterAllHotkeys()
    {
        _registerHotKeyBackend.UnregisterAll(_mainHwnd);
        _rawInputBackend.UnregisterAll(_mainHwnd);
        RefreshActiveHotkeys();
        HotkeyStatusMessage = "All hotkeys unregistered.";
        _logger.Log(LogLevelEntry.Information, "HotkeyLab", "UnregisterAll", "Unregistered all hotkeys from both backends.");
    }

    private void RefreshActiveHotkeys()
    {
        ActiveHotkeys.Clear();
        foreach (var r in _registerHotKeyBackend.GetRegistrations()) ActiveHotkeys.Add(r);
        foreach (var r in _rawInputBackend.GetRegistrations()) ActiveHotkeys.Add(r);
    }

    private void OnHotkeyTriggered(object? sender, HotkeyEventDto e)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            HotkeyEvents.Insert(0, e);
            while (HotkeyEvents.Count > 100)
            {
                HotkeyEvents.RemoveAt(HotkeyEvents.Count - 1);
            }
            _logger.Log(LogLevelEntry.Information, "HotkeyLab", "Triggered", $"{e.Backend}: {e.Gesture} ({e.KeyState})");
        });
    }

    private void RefreshProcesses()
    {
        var all = _processInspector.ListProcesses(250);
        var filtered = string.IsNullOrWhiteSpace(ProcessSearchText)
            ? all
            : all.Where(p => p.ProcessName.Contains(ProcessSearchText, StringComparison.OrdinalIgnoreCase)
                          || p.Pid.ToString().Contains(ProcessSearchText, StringComparison.OrdinalIgnoreCase));

        Processes.Clear();
        foreach (var item in filtered)
        {
            Processes.Add(item);
        }
    }

    private void OnLogAdded(object? sender, StructuredLogEntry entry)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (MatchesLogFilter(entry))
            {
                FilteredLogs.Insert(0, entry);
                while (FilteredLogs.Count > 500)
                {
                    FilteredLogs.RemoveAt(FilteredLogs.Count - 1);
                }
            }
        });
    }

    private void RefreshLogs()
    {
        FilteredLogs.Clear();
        foreach (var entry in _logger.GetEntries().Reverse())
        {
            if (MatchesLogFilter(entry))
            {
                FilteredLogs.Add(entry);
            }
        }
    }

    private bool MatchesLogFilter(StructuredLogEntry entry)
    {
        if (!string.Equals(SelectedLogLevelFilter, "All", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(entry.Level.ToString(), SelectedLogLevelFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(LogSearchText))
        {
            return entry.Message.Contains(LogSearchText, StringComparison.OrdinalIgnoreCase)
                || entry.Module.Contains(LogSearchText, StringComparison.OrdinalIgnoreCase)
                || entry.EventName.Contains(LogSearchText, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private async Task ExportLogsAsync(bool isJson)
    {
        var ext = isJson ? "json" : "md";
        var path = Path.Combine(_reportService.ReportsDirectory, $"logs-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.{ext}");
        var entries = _logger.GetEntries();
        if (isJson)
        {
            await _reportService.ExportLogsToJsonAsync(entries, path);
        }
        else
        {
            await _reportService.ExportLogsToMarkdownAsync(entries, path);
        }
        ReportStatusMessage = $"Logs exported to {path}";
    }

    private async Task ExportLatestResultAsync(bool isJson)
    {
        if (LatestResult is null)
        {
            ReportStatusMessage = "Run an experiment first before exporting a report.";
            return;
        }

        var ext = isJson ? "json" : "md";
        var path = Path.Combine(_reportService.ReportsDirectory, $"report-{LatestResult.ExperimentId}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.{ext}");
        if (isJson)
        {
            await _reportService.ExportResultToJsonAsync(LatestResult, path);
        }
        else
        {
            await _reportService.ExportResultToMarkdownAsync(LatestResult, path);
        }
        ReportStatusMessage = $"Report exported to {path}";
    }

    private static BitmapImage BytesToBitmapImage(byte[] pngBytes)
    {
        using var ms = new MemoryStream(pngBytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = ms;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public void Dispose()
    {
        _registerHotKeyBackend.UnregisterAll(_mainHwnd);
        _rawInputBackend.UnregisterAll(_mainHwnd);
        _overlayWindow?.Close();
        _behaviorSampleWindow?.Close();
    }
}
