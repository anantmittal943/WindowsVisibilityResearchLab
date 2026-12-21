using System.Net.Http;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using WindowsVisibilityResearchLab.App.Services;
using WindowsVisibilityResearchLab.App.ViewModels;
using WindowsVisibilityResearchLab.App.Views;
using WindowsVisibilityResearchLab.App.Windows;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Services;
using WindowsVisibilityResearchLab.Experiments;
using WindowsVisibilityResearchLab.Infrastructure;
using WindowsVisibilityResearchLab.Infrastructure.Configuration;
using WindowsVisibilityResearchLab.Infrastructure.Llm;
using WindowsVisibilityResearchLab.Infrastructure.Logging;
using WindowsVisibilityResearchLab.Infrastructure.Reports;
using WindowsVisibilityResearchLab.Infrastructure.Security;
using WindowsVisibilityResearchLab.Windows.Services;

namespace WindowsVisibilityResearchLab.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;
    public bool IsExiting { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        var settingsService = _serviceProvider.GetRequiredService<ISettingsService>();
        await settingsService.LoadAsync();

        var logger = _serviceProvider.GetRequiredService<ILabLogger>();
        logger.Log(LogLevelEntry.Information, "App", "Startup", "Windows Visibility Research Lab started (Overlay primary mode).");

        var overlay = _serviceProvider.GetRequiredService<OverlayWindow>();
        var overlayVm = _serviceProvider.GetRequiredService<OverlayViewModel>();
        var shortcuts = _serviceProvider.GetRequiredService<GlobalShortcutManager>();
        MainWindow = overlay;

        shortcuts.ToggleOverlayRequested += (_, _) => overlay.Dispatcher.InvokeAsync(overlay.ToggleVisibility);
        shortcuts.ToggleCompactModeRequested += (_, _) => overlay.Dispatcher.InvokeAsync(overlay.ToggleCompactMode);
        shortcuts.CaptureTextRequested += (_, _) => overlay.Dispatcher.InvokeAsync(() =>
        {
            if (overlayVm.CaptureTextCommand.CanExecute(null))
            {
                overlayVm.CaptureTextCommand.Execute(null);
            }
        });
        shortcuts.CaptureScreenshotRequested += (_, _) => overlay.Dispatcher.InvokeAsync(() =>
        {
            if (overlayVm.CaptureScreenshotCommand.CanExecute(null))
            {
                overlayVm.CaptureScreenshotCommand.Execute(null);
            }
        });
        shortcuts.ClearContextRequested += (_, _) => overlay.Dispatcher.InvokeAsync(() =>
            overlayVm.ClearContextAndPromptCommand.Execute(null));

        overlay.OpenSettingsRequested += (_, _) =>
        {
            var settingsWin = _serviceProvider.GetRequiredService<ProviderSettingsWindow>();
            settingsWin.Owner = overlay;
            if (settingsWin.ShowDialog() == true)
            {
                overlay.RefreshFromSettings();
                shortcuts.RegisterAll(overlay.Handle);
                if (shortcuts.RegistrationWarnings.Count > 0)
                {
                    overlayVm.CaptureWarningText = string.Join(" | ", shortcuts.RegistrationWarnings);
                    overlayVm.HasCaptureWarning = true;
                }
            }
        };

        overlay.OpenResearchLabRequested += (_, _) =>
        {
            var dashboard = _serviceProvider.GetRequiredService<MainWindow>();
            dashboard.Show();
            dashboard.Activate();
        };

        overlay.ExitApplicationRequested += (_, _) =>
        {
            IsExiting = true;
            shortcuts.Dispose();
            _serviceProvider.GetService<MainViewModel>()?.Dispose();
            Shutdown();
        };

        overlay.Show();
        shortcuts.RegisterAll(overlay.Handle);
        if (shortcuts.RegistrationWarnings.Count > 0)
        {
            overlayVm.CaptureWarningText = string.Join(" | ", shortcuts.RegistrationWarnings);
            overlayVm.HasCaptureWarning = true;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        IsExiting = true;
        if (_serviceProvider is not null)
        {
            _serviceProvider.GetService<GlobalShortcutManager>()?.Dispose();
            var logger = _serviceProvider.GetService<ILabLogger>();
            logger?.Log(LogLevelEntry.Information, "App", "Shutdown", "Application shutting down cleanly.");
            _serviceProvider.Dispose();
        }
        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        var paths = new LabPaths();
        services.AddSingleton(paths);

        services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(120) });

        services.AddSingleton<ILabLogger, LabLogger>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<ISecretStore, DpapiSecretStore>();
        services.AddSingleton<IReportService, ReportService>();
        services.AddSingleton<IExperimentRunner, ExperimentRunner>();

        services.AddSingleton<IEnvironmentInfoService, EnvironmentInfoService>();
        services.AddSingleton<IWindowBehaviorService, WindowBehaviorService>();
        services.AddSingleton<IScreenCaptureService, ScreenCaptureService>();
        services.AddSingleton<ICdpService, CdpClientService>();
        services.AddSingleton<ExtensionBridgeService>();
        services.AddSingleton<IScreenshotBackendService, ScreenshotBackendService>();
        services.AddSingleton<ITextCaptureService, TextCaptureService>();
        services.AddSingleton<RegisterHotKeyBackend>();
        services.AddSingleton<RawInputHotkeyBackend>();
        services.AddSingleton<GlobalShortcutManager>();
        services.AddSingleton<IProcessInspectorService, ProcessInspectorService>();
        services.AddSingleton<ISecurityObservabilityService, SecurityObservabilityService>();
        services.AddSingleton<IPackagingInspectorService, PackagingInspectorService>();

        services.AddSingleton<ILLMProvider, OpenRouterProvider>();
        services.AddSingleton<ILLMProvider, NvidiaProvider>();
        services.AddSingleton<ILLMProvider, GroqProvider>();
        services.AddSingleton<ILLMProvider, GeminiProvider>();
        services.AddSingleton<IChatEngine, ChatEngine>();

        services.AddTransient<DisplayAffinityExperiment>();
        services.AddTransient<CaptureCompatibilityExperiment>();
        services.AddTransient<WindowBehaviorExperiment>();
        services.AddTransient<ProcessMetadataExperiment>();
        services.AddTransient(sp => new PackagingComparisonExperiment(
            sp.GetRequiredService<ILabLogger>(),
            sp.GetRequiredService<IEnvironmentInfoService>(),
            sp.GetRequiredService<IPackagingInspectorService>(),
            sp.GetRequiredService<LabPaths>().PackagingWorkspaceDirectory));
        services.AddTransient(sp => new SecurityObservabilityExperiment(
            sp.GetRequiredService<ILabLogger>(),
            sp.GetRequiredService<IEnvironmentInfoService>(),
            sp.GetRequiredService<ISecurityObservabilityService>(),
            AppContext.BaseDirectory));

        services.AddSingleton<OverlayViewModel>();
        services.AddSingleton<OverlayWindow>();
        services.AddTransient<ProviderSettingsWindow>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
    }
}
