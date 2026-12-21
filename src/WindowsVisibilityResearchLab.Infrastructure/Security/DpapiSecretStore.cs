using System.Collections.Concurrent;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using WindowsVisibilityResearchLab.Core.Enums;
using WindowsVisibilityResearchLab.Core.Interfaces;

namespace WindowsVisibilityResearchLab.Infrastructure.Security;

[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore : ISecretStore
{
    private static readonly byte[] AppEntropy = Encoding.UTF8.GetBytes("WindowsVisibilityResearchLab.Dpapi.v1");

    private readonly LabPaths _paths;
    private readonly ILabLogger _logger;
    private readonly ConcurrentDictionary<string, string> _ephemeralSecrets = new(StringComparer.OrdinalIgnoreCase);

    public DpapiSecretStore(LabPaths paths, ILabLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public async Task SaveSecretAsync(
        string provider,
        string secret,
        bool ephemeralOnly = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentNullException.ThrowIfNull(secret);

        var normalized = SanitizeProviderName(provider);
        if (ephemeralOnly)
        {
            _ephemeralSecrets[normalized] = secret;
            DeletePersistedFileIfExists(normalized);
            _logger.Log(LogLevelEntry.Information, "DpapiSecretStore", "SaveEphemeral",
                $"Stored in-memory ephemeral secret for provider '{normalized}' (not persisted to disk).");
            return;
        }

        _ephemeralSecrets.TryRemove(normalized, out _);
        _paths.EnsureDirectoriesExist();

        var plainBytes = Encoding.UTF8.GetBytes(secret);
        try
        {
            var protectedBytes = ProtectedData.Protect(plainBytes, AppEntropy, DataProtectionScope.CurrentUser);
            var targetFile = GetProviderFilePath(normalized);
            await File.WriteAllBytesAsync(targetFile, protectedBytes, cancellationToken).ConfigureAwait(false);
            _logger.Log(LogLevelEntry.Information, "DpapiSecretStore", "SaveDpapi",
                $"Encrypted and persisted secret for provider '{normalized}' using DPAPI CurrentUser scope.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public async Task<string?> LoadSecretAsync(string provider, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        var normalized = SanitizeProviderName(provider);

        if (_ephemeralSecrets.TryGetValue(normalized, out var memSecret))
        {
            return memSecret;
        }

        var filePath = GetProviderFilePath(normalized);
        if (!File.Exists(filePath))
        {
            return null;
        }

        try
        {
            var protectedBytes = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
            var plainBytes = ProtectedData.Unprotect(protectedBytes, AppEntropy, DataProtectionScope.CurrentUser);
            try
            {
                return Encoding.UTF8.GetString(plainBytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }
        catch (CryptographicException ex)
        {
            _logger.Log(LogLevelEntry.Error, "DpapiSecretStore", "DecryptFailed",
                $"DPAPI decryption failed for provider '{normalized}': {ex.Message}", exception: ex);
            return null;
        }
    }

    public Task DeleteSecretAsync(string provider, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        var normalized = SanitizeProviderName(provider);

        _ephemeralSecrets.TryRemove(normalized, out _);
        DeletePersistedFileIfExists(normalized);

        _logger.Log(LogLevelEntry.Information, "DpapiSecretStore", "DeleteSecret",
            $"Removed stored secret for provider '{normalized}'.");
        return Task.CompletedTask;
    }

    public bool HasSecret(string provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            return false;
        }

        var normalized = SanitizeProviderName(provider);
        return _ephemeralSecrets.ContainsKey(normalized) || File.Exists(GetProviderFilePath(normalized));
    }

    public bool IsEphemeral(string provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            return false;
        }

        return _ephemeralSecrets.ContainsKey(SanitizeProviderName(provider));
    }

    public IReadOnlyList<string> ListConfiguredProviders()
    {
        var providers = new HashSet<string>(_ephemeralSecrets.Keys, StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(_paths.SecretsDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(_paths.SecretsDirectory, "*.dpapi"))
            {
                providers.Add(Path.GetFileNameWithoutExtension(file));
            }
        }

        return providers.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private string GetProviderFilePath(string normalizedProvider) =>
        Path.Combine(_paths.SecretsDirectory, $"{normalizedProvider}.dpapi");

    private void DeletePersistedFileIfExists(string normalizedProvider)
    {
        var path = GetProviderFilePath(normalizedProvider);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static string SanitizeProviderName(string provider)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(provider.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            throw new ArgumentException("Provider name cannot be empty.", nameof(provider));
        }

        return cleaned;
    }
}
