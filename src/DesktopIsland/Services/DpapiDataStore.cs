using System.IO;
using System.Security.Cryptography;
using System.Text;
using Google.Apis.Util.Store;
using Newtonsoft.Json;

namespace DesktopIsland.Services;

/// <summary>
/// Google OAuth IDataStore implementation that encrypts every token payload at rest
/// using Windows DPAPI (ProtectedData, DataProtectionScope.CurrentUser).
/// </summary>
public sealed class DpapiDataStore : IDataStore
{
    private static readonly byte[] AdditionalEntropy =
        Encoding.UTF8.GetBytes("DesktopIsland.GoogleCalendar.OAuth.DPAPI.v1");

    private readonly string _storageDirectory;

    public DpapiDataStore(string? storageDirectory = null)
    {
        var dir = storageDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DesktopIsland",
            "GoogleCalendar",
            "Tokens");
        _storageDirectory = Path.GetFullPath(dir);
    }

    public string StorageDirectory => _storageDirectory;

    public bool HasStoredTokens()
    {
        if (!Directory.Exists(_storageDirectory))
        {
            return false;
        }

        return Directory.EnumerateFiles(_storageDirectory, "*.dpapi").Any();
    }

    public Task StoreAsync<T>(string key, T value)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Key must not be empty.", nameof(key));
        }

        Directory.CreateDirectory(_storageDirectory);
        var filePath = GetTokenFilePath<T>(key);

        var json = JsonConvert.SerializeObject(value);
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var encryptedBytes = ProtectedData.Protect(plainBytes, AdditionalEntropy, DataProtectionScope.CurrentUser);

        var tempPath = filePath + ".tmp";
        File.WriteAllBytes(tempPath, encryptedBytes);
        File.Move(tempPath, filePath, overwrite: true);

        return Task.CompletedTask;
    }

    public Task DeleteAsync<T>(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Key must not be empty.", nameof(key));
        }

        var filePath = GetTokenFilePath<T>(key);
        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }

        return Task.CompletedTask;
    }

    public Task<T> GetAsync<T>(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Key must not be empty.", nameof(key));
        }

        var filePath = GetTokenFilePath<T>(key);
        if (!File.Exists(filePath))
        {
            return Task.FromResult<T>(default!);
        }

        try
        {
            var encryptedBytes = File.ReadAllBytes(filePath);
            var plainBytes = ProtectedData.Unprotect(encryptedBytes, AdditionalEntropy, DataProtectionScope.CurrentUser);
            var json = Encoding.UTF8.GetString(plainBytes);
            var deserialized = JsonConvert.DeserializeObject<T>(json);
            return Task.FromResult(deserialized!);
        }
        catch
        {
            // Corrupt or cross-user token blob should fail closed rather than crash the app.
            return Task.FromResult<T>(default!);
        }
    }

    public Task ClearAsync()
    {
        if (Directory.Exists(_storageDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(_storageDirectory, "*.dpapi"))
            {
                try
                {
                    File.Delete(file);
                }
                catch
                {
                    // Best-effort cleanup.
                }
            }
        }

        return Task.CompletedTask;
    }

    private string GetTokenFilePath<T>(string key)
    {
        var composite = $"{typeof(T).FullName}:{key}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(composite));
        var fileName = Convert.ToHexString(hash).ToLowerInvariant() + ".dpapi";
        return Path.Combine(_storageDirectory, fileName);
    }
}
