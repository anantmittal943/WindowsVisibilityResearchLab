# Experiments Guide

## 1. Overlay Lab
- Configure opacity, width, height, monitor index, initial offsets, `Topmost`, `NonActivating` (`WS_EX_NOACTIVATE`), and resize handles.
- Click **Show Overlay** to spawn the identifiable floating overlay, drag it by its header, and click **Apply & Save Settings** to persist to `%LOCALAPPDATA%\WindowsVisibilityResearchLab\settings.json`.

## 2. Screen Capture Lab
- **Experiment A (Normal Window)**: Creates a controlled sample window with `WDA_NONE`, captures it, and shows the preview.
- **Experiment B (Display Affinity)**: Applies `WDA_NONE`, `WDA_MONITOR`, or `WDA_EXCLUDEFROMCAPTURE` to the sample window, logs `SetWindowDisplayAffinity` return/error state, captures via the selected method, and displays expected vs observed visibility.
- **Experiment C (Compatibility Matrix)**: Compares `DesktopBitBlt`, `PrintWindow`, `ApplicationScreenshot`, and `WindowsGraphicsCapture` (explicitly marked unsupported in this build).

## 3. Window Behavior Lab
- Opens a controlled sample window and toggles `WS_EX_TOPMOST`, `WS_EX_TOOLWINDOW`, `WS_EX_NOACTIVATE`, and `WS_EX_LAYERED` while displaying live `GWL_STYLE` and `GWL_EXSTYLE` hex values. Click **Reset to Normal** to clear all test flags.

## 4. Hotkey Lab
- Enter a gesture (e.g., `Ctrl+Alt+Space`), choose `RegisterHotKey` or `RawInput`, and click **Register Shortcut**.
- Observe registration status (including OS conflict errors) and live events. Click **Unregister All** to release bindings.

## 5. Process Metadata Lab
- Lists active processes read-only, inspects PID/path/PPID/SHA-256/Authenticode status, and includes a one-click **Inspect System32 RuntimeBroker.exe** baseline button.

## 6. .NET Packaging Lab
- Click **Run Packaging Comparison (`dotnet publish`)** to build and publish a sample probe app in Framework-Dependent, Self-Contained, and Self-Contained Single-File modes, measuring total output size, executable size, file count, startup latency, and host markers (`DotNetRuntimeInfo`, `CLRDEBUGINFO`, `MINIDUMP_EMBEDDED_AUXILIARY_PROVIDER`).

## 7. Security Observability & DPAPI Lab
- **Security Observability**: Collects read-only self-audit indicators (executable path, signature, startup method, Defender exclusion key read status, PID/PPID) and exports JSON/Markdown reports.
- **Settings & DPAPI**: Stores provider secrets encrypted with `ProtectedData` (`DataProtectionScope.CurrentUser`) or in ephemeral session-only memory without logging plaintext values.
