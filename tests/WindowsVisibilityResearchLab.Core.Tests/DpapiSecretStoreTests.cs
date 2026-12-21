using System.Runtime.Versioning;
using WindowsVisibilityResearchLab.Infrastructure;
using WindowsVisibilityResearchLab.Infrastructure.Logging;
using WindowsVisibilityResearchLab.Infrastructure.Security;

namespace WindowsVisibilityResearchLab.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "WVRL_Dpapi_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveLoadDelete_DpapiCurrentUser_RoundTripsAndCleansUp()
    {
        var paths = new LabPaths(_tempDir);
        var logger = new LabLogger(paths);
        var store = new DpapiSecretStore(paths, logger);

        await store.SaveSecretAsync("Groq", "test-secret-value-1234", ephemeralOnly: false);
        Assert.True(store.HasSecret("Groq"));
        Assert.False(store.IsEphemeral("Groq"));

        var loaded = await store.LoadSecretAsync("Groq");
        Assert.Equal("test-secret-value-1234", loaded);

        // Verify disk file is not plaintext
        var rawFile = await File.ReadAllTextAsync(Path.Combine(paths.SecretsDirectory, "Groq.dpapi"));
        Assert.DoesNotContain("test-secret-value-1234", rawFile);

        await store.DeleteSecretAsync("Groq");
        Assert.False(store.HasSecret("Groq"));
        Assert.Null(await store.LoadSecretAsync("Groq"));
    }

    [Fact]
    public async Task EphemeralMode_DoesNotPersistToDisk()
    {
        var paths = new LabPaths(_tempDir);
        var logger = new LabLogger(paths);
        var store = new DpapiSecretStore(paths, logger);

        await store.SaveSecretAsync("Gemini", "ephemeral-token", ephemeralOnly: true);
        Assert.True(store.HasSecret("Gemini"));
        Assert.True(store.IsEphemeral("Gemini"));
        Assert.False(File.Exists(Path.Combine(paths.SecretsDirectory, "Gemini.dpapi")));
        Assert.Equal("ephemeral-token", await store.LoadSecretAsync("Gemini"));
    }

    [Fact]
    public async Task CorruptedDpapiFile_ReturnsNullGracefully()
    {
        var paths = new LabPaths(_tempDir);
        paths.EnsureDirectoriesExist();
        var logger = new LabLogger(paths);
        var store = new DpapiSecretStore(paths, logger);

        await File.WriteAllBytesAsync(Path.Combine(paths.SecretsDirectory, "Broken.dpapi"), [1, 2, 3, 4, 5]);
        var loaded = await store.LoadSecretAsync("Broken");
        Assert.Null(loaded);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
