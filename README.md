# Windows Visibility Research Lab

A modular C#/.NET WPF desktop application for studying Windows overlay behavior, window visibility, screen-capture APIs (`SetWindowDisplayAffinity`, `BitBlt`, `PrintWindow`), global hotkey backends (`RegisterHotKey` vs `WM_INPUT`), read-only process metadata, .NET single-file packaging, DPAPI credential protection, and security observability.

> **SDK Note:** Built targeting `.NET 9` (`net9.0` / `net9.0-windows`) because `.NET 9.0.312` is installed in this environment.

## Installation

1. Publish or download the release package (`WindowsVisibilityResearchLab.exe`).
2. Run the user-scoped installer (no elevation, no system directories, no Defender exclusions):
   ```powershell
   .\scripts\install.ps1
   ```
   This installs to `%LOCALAPPDATA%\WindowsVisibilityResearchLab\WindowsVisibilityResearchLab.exe`.

## Uninstallation

```powershell
.\scripts\uninstall.ps1
```

To also remove saved settings, logs, reports, and DPAPI secrets (`%LOCALAPPDATA%\WindowsVisibilityResearchLab`):
```powershell
.\scripts\uninstall.ps1 -CleanAppData
```

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Windows APIs](docs/WINDOWS_APIS.md)
- [Experiments Guide](docs/EXPERIMENTS.md)
- [Security & Boundaries](docs/SECURITY.md)
- [Build & Publish](docs/BUILD.md)
