param(
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $root "publish\win-x64"
}

Push-Location $root
try {
    dotnet publish "src\WindowsVisibilityResearchLab.App\WindowsVisibilityResearchLab.App.csproj" `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $OutputDir

    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Host "Published to: $OutputDir" -ForegroundColor Green
}
finally {
    Pop-Location
}
