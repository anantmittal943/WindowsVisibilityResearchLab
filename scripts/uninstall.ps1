[CmdletBinding()]
param(
    [switch]$CleanAppData = $false
)

$ErrorActionPreference = "Stop"
$installDir = Join-Path $env:LOCALAPPDATA "WindowsVisibilityResearchLab"
$targetExe = Join-Path $installDir "WindowsVisibilityResearchLab.exe"

Get-Process -Name "WindowsVisibilityResearchLab" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

if (Test-Path $targetExe) {
    Remove-Item -Path $targetExe -Force -ErrorAction Stop
    Write-Host "Removed $targetExe" -ForegroundColor Green
}

if ($CleanAppData) {
    if (Test-Path $installDir) {
        Remove-Item -Path $installDir -Recurse -Force -ErrorAction Stop
        Write-Host "Removed all application data at $installDir" -ForegroundColor Green
    }
}
else {
    Write-Host "User configuration, logs, and DPAPI secrets preserved in $installDir. Pass -CleanAppData to remove." -ForegroundColor Gray
}
