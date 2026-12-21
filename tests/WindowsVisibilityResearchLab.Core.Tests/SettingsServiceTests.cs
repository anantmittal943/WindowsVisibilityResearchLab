using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Models;
using WindowsVisibilityResearchLab.Infrastructure;
using WindowsVisibilityResearchLab.Infrastructure.Configuration;
using WindowsVisibilityResearchLab.Infrastructure.Logging;

namespace WindowsVisibilityResearchLab.Core.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "WVRL_Test_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAndLoad_RoundTripsConfiguration()
    {
        var paths = new LabPaths(_tempDir);
        var logger = new LabLogger(paths);
        var service = new SettingsService(paths, logger);

        service.Current.Overlay.Opacity = 0.75;
        service.Current.Overlay.Width = 500;
        service.Current.Hotkeys.ToggleOverlayShortcut = "Ctrl+Shift+L";
        await service.SaveAsync();

        var reloaded = new SettingsService(paths, logger);
        var loaded = await reloaded.LoadAsync();

        Assert.Equal(0.75, loaded.Overlay.Opacity);
        Assert.Equal(500, loaded.Overlay.Width);
        Assert.Equal("Ctrl+Shift+L", loaded.Hotkeys.ToggleOverlayShortcut);
        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
    }

    [Fact]
    public void MigrateIfNeeded_UpgradesV1SchemaWithoutLosingUserValues()
    {
        const string v1Json = """
            {
              "schemaVersion": 1,
              "theme": "Dark",
              "overlay": {
                "opacity": 0.65,
                "width": 640
              }
            }
            """;

        var migrated = SettingsService.MigrateIfNeeded(v1Json, out var wasMigrated);

        Assert.True(wasMigrated);
        Assert.Equal(AppSettings.CurrentSchemaVersion, migrated.SchemaVersion);
        Assert.Equal(0.65, migrated.Overlay.Opacity);
        Assert.Equal(640, migrated.Overlay.Width);
        Assert.Equal("OpenRouter", migrated.Providers.ActiveProvider);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
