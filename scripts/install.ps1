[CmdletBinding()]
param(
    [string]$SourceDir = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($SourceDir)) {
    $SourceDir = Join-Path $root "publish\win-x64"
}

$sourceExe = Join-Path $SourceDir "WindowsVisibilityResearchLab.exe"
if (-not (Test-Path $sourceExe)) {
    throw "Published executable not found at '$sourceExe'. Run scripts\publish.ps1 first."
}

$installDir = Join-Path $env:LOCALAPPDATA "WindowsVisibilityResearchLab"
$targetExe = Join-Path $installDir "WindowsVisibilityResearchLab.exe"

Get-Process -Name "WindowsVisibilityResearchLab" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

New-Item -ItemType Directory -Path $installDir -Force | Out-Null
Copy-Item -Path $sourceExe -Destination $targetExe -Force

Write-Host "Installed WindowsVisibilityResearchLab.exe to $installDir" -ForegroundColor Green
