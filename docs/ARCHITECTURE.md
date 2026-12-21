# Architecture — Windows Visibility Research Lab

## Overview

`WindowsVisibilityResearchLab` is structured into five decoupled assemblies following Clean Architecture + MVVM:

```text
WindowsVisibilityResearchLab.App (WPF UI, DI, ViewModels, Views, OverlayWindow)
  ├── WindowsVisibilityResearchLab.Experiments (Controlled IExperiment implementations)
  ├── WindowsVisibilityResearchLab.Infrastructure (JSON Settings, DPAPI, Logging, Reports)
  ├── WindowsVisibilityResearchLab.Windows (Win32 P/Invoke, GDI Capture, Hotkeys, Process/Packaging)
  └── WindowsVisibilityResearchLab.Core (Models, Enums, Interfaces, ExperimentRunner)
```

## Module Boundaries

1. **`WindowsVisibilityResearchLab.Core`** (`net9.0`):
   - Zero dependencies on WPF or Win32 APIs.
   - Defines `IExperiment`, `IExperimentRunner`, `ILabLogger`, `ISettingsService`, `ISecretStore`, `IReportService`, and OS service interfaces (`IWindowBehaviorService`, `IScreenCaptureService`, `IHotkeyBackend`, `IProcessInspectorService`, `ISecurityObservabilityService`, `IPackagingInspectorService`).
   - Implements `ExperimentRunner` to enforce single-experiment execution, cancellation, exception capture, and guaranteed cleanup.

2. **`WindowsVisibilityResearchLab.Windows`** (`net9.0-windows`):
   - Encapsulates all Win32 P/Invoke declarations in `Native/Win32Methods.cs`.
   - Wraps native APIs in testable services (`EnvironmentInfoService`, `WindowBehaviorService`, `ScreenCaptureService`, `RegisterHotKeyBackend`, `RawInputHotkeyBackend`, `ProcessInspectorService`, `SecurityObservabilityService`, `PackagingInspectorService`).

3. **`WindowsVisibilityResearchLab.Infrastructure`** (`net9.0`):
   - `LabPaths`: stores settings, logs, reports, and encrypted secrets under `%LOCALAPPDATA%\WindowsVisibilityResearchLab`.
   - `SettingsService`: JSON persistence with schema versioning (`SchemaVersion = 2`) and v1-to-v2 migration.
   - `DpapiSecretStore`: `ProtectedData.Protect`/`Unprotect` with `DataProtectionScope.CurrentUser` and optional ephemeral in-memory mode.
   - `LabLogger`: thread-safe structured logging to memory + JSONL files.
   - `ReportService`: JSON and Markdown report/log exporters.

4. **`WindowsVisibilityResearchLab.Experiments`** (`net9.0-windows`):
   - Implements `DisplayAffinityExperiment`, `CaptureCompatibilityExperiment`, `WindowBehaviorExperiment`, `ProcessMetadataExperiment`, `PackagingComparisonExperiment`, and `SecurityObservabilityExperiment` using `ControlledSampleWindow`.

5. **`WindowsVisibilityResearchLab.App`** (`net9.0-windows`, WPF `WinExe`):
   - Configures `Microsoft.Extensions.DependencyInjection` in `App.xaml.cs`.
   - Provides the dark-themed 10-page navigation shell (`MainWindow.xaml`) and floating `OverlayWindow.xaml`.
