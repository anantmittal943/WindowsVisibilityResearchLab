# Build, Test, and Publish Guide

> **SDK Note:** While the specification targets .NET 10 LTS, the current build environment has **.NET 9.0.312 SDK** installed, so projects target `net9.0` / `net9.0-windows` as the documented compatible alternative.

## Prerequisites
- Windows 10 (2004+) or Windows 11 (x64)
- .NET 9 SDK (`dotnet --version`)

## Commands

### Restore & Build
```powershell
dotnet restore src/WindowsVisibilityResearchLab.App/WindowsVisibilityResearchLab.App.csproj
dotnet build src/WindowsVisibilityResearchLab.App/WindowsVisibilityResearchLab.App.csproj -c Release
```

### Run Automated Tests
```powershell
dotnet test tests/WindowsVisibilityResearchLab.Core.Tests/WindowsVisibilityResearchLab.Core.Tests.csproj
dotnet test tests/WindowsVisibilityResearchLab.Windows.Tests/WindowsVisibilityResearchLab.Windows.Tests.csproj
```

### Publish Self-Contained Single-File (win-x64)
```powershell
dotnet publish src/WindowsVisibilityResearchLab.App/WindowsVisibilityResearchLab.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish/win-x64
```

Or use the helper scripts in `scripts/`:
- `.\scripts\build.ps1`
- `.\scripts\test.ps1`
- `.\scripts\publish.ps1`
