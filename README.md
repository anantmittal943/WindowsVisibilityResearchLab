# Windows Visibility Research Lab (v1.3.0)

A full-black (`#000000`) floating AI coding & visibility research overlay for Windows 10/11 (x64) with multi-provider LLM streaming (**OpenRouter**, **NVIDIA NIM**, **Groq**, **Google Gemini**), layered text capture (**CDP DOM → UI Automation → Windows OCR**), targeted region/window screenshot capture, global shortcuts, and a 10-page Windows internals Research Lab dashboard.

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

- [Changelog (v1.3.0)](CHANGELOG.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Windows APIs](docs/WINDOWS_APIS.md)
- [Experiments Guide](docs/EXPERIMENTS.md)
- [Security & Boundaries](docs/SECURITY.md)
- [Build & Publish](docs/BUILD.md)
