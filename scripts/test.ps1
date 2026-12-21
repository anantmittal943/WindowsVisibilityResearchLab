$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    dotnet test "tests\WindowsVisibilityResearchLab.Core.Tests\WindowsVisibilityResearchLab.Core.Tests.csproj"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    dotnet test "tests\WindowsVisibilityResearchLab.Windows.Tests\WindowsVisibilityResearchLab.Windows.Tests.csproj"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
finally {
    Pop-Location
}
