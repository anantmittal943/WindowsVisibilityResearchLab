using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Infrastructure.Configuration;

public sealed class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly LabPaths _paths;
    private readonly ILabLogger _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public SettingsService(LabPaths paths, ILabLogger logger)
    {
        _paths = paths;
        _logger = logger;
        Current = new AppSettings();
    }

    public AppSettings Current { get; private set; }
    public string SettingsFilePath => _paths.SettingsPath;

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _paths.EnsureDirectoriesExist();
            if (!File.Exists(_paths.SettingsPath))
            {
                Current = new AppSettings();
                await SaveInternalAsync(Current, cancellationToken).ConfigureAwait(false);
                return Current;
            }

            var json = await File.ReadAllTextAsync(_paths.SettingsPath, cancellationToken).ConfigureAwait(false);
            var migrated = MigrateIfNeeded(json, out var wasMigrated);
            Current = migrated;

            if (wasMigrated)
            {
                _logger.Log(LogLevelEntry.Information, "SettingsService", "SchemaMigrated",
                    $"Migrated settings schema to v{AppSettings.CurrentSchemaVersion}.");
                await SaveInternalAsync(Current, cancellationToken).ConfigureAwait(false);
            }

            return Current;
        }
        catch (Exception ex)
        {
            _logger.Log(LogLevelEntry.Warning, "SettingsService", "LoadFailed",
                $"Failed to load settings, using defaults: {ex.Message}", exception: ex);
            Current = new AppSettings();
            return Current;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SaveInternalAsync(Current, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<AppSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Current = new AppSettings();
            await SaveInternalAsync(Current, cancellationToken).ConfigureAwait(false);
            return Current;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public static AppSettings MigrateIfNeeded(string rawJson, out bool wasMigrated)
    {
        wasMigrated = false;
        var root = JsonNode.Parse(rawJson)?.AsObject();
        if (root is null)
        {
            return new AppSettings();
        }

        var version = root["schemaVersion"]?.GetValue<int>()
            ?? root["SchemaVersion"]?.GetValue<int>()
            ?? 1;

        if (version < 3)
        {
            wasMigrated = true;
            if (root["providers"] is null && root["Providers"] is null)
            {
                root["providers"] = new JsonObject
                {
                    ["activeProvider"] = "OpenRouter",
                    ["ephemeralModeDefault"] = false,
                    ["configuredProviders"] = new JsonArray("OpenRouter", "NVIDIA", "Groq", "Gemini")
                };
            }

            root["schemaVersion"] = AppSettings.CurrentSchemaVersion;
        }

        var parsed = root.Deserialize<AppSettings>(JsonOptions) ?? new AppSettings();
        parsed.SchemaVersion = AppSettings.CurrentSchemaVersion;
        foreach (var kv in ProviderSettings.CreateDefaultProfiles())
        {
            if (!parsed.Providers.Profiles.ContainsKey(kv.Key))
            {
                parsed.Providers.Profiles[kv.Key] = kv.Value;
            }
        }

        if (string.Equals(parsed.Providers.ActiveProvider, "ResearchMock", StringComparison.OrdinalIgnoreCase))
        {
            parsed.Providers.ActiveProvider = "OpenRouter";
        }

        return parsed;
    }

    private async Task SaveInternalAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        _paths.EnsureDirectoriesExist();
        var tempPath = _paths.SettingsPath + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, _paths.SettingsPath, overwrite: true);
    }
}
