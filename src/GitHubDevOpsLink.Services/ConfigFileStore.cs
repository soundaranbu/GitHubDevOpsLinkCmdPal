using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Services;

// Reads and writes a JSON configuration file. The access token is encrypted in the file; the objects handed out keep it readable.
internal sealed class ConfigFileStore<T>(
    string displayName,
    Func<string> getPath,
    JsonTypeInfo<T> typeInfo,
    Func<T, string?> getToken,
    Func<T, string?, T> withToken,
    ILogger logger)
    where T : class
{
    public T? Load()
    {
        try
        {
            string path = getPath();
            logger.LogInformation("Loading {Name} configuration from: {ConfigPath}", displayName, path);

            if (!File.Exists(path))
            {
                logger.LogWarning("{Name} configuration file not found at: {ConfigPath}", displayName, path);
                return null;
            }

            var stored = JsonSerializer.Deserialize(File.ReadAllText(path), typeInfo);
            if (stored == null)
            {
                logger.LogWarning("{Name} configuration file exists but deserialization returned null", displayName);
                return null;
            }

            string? storedToken = getToken(stored);
            var config = withToken(stored, TokenProtector.Unprotect(storedToken));

            if (!string.IsNullOrEmpty(storedToken) && !TokenProtector.IsProtected(storedToken))
            {
                // A token saved before encryption was added is encrypted in the file now
                Save(config);
            }
            else if (getToken(config) == null && !string.IsNullOrEmpty(storedToken))
            {
                logger.LogWarning("The stored {Name} token could not be decrypted; enter it again in the configuration", displayName);
            }

            return config;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogError(ex, "Failed to load {Name} configuration", displayName);
            return null;
        }
    }

    public void Save(T config)
    {
        var stored = withToken(config, TokenProtector.Protect(getToken(config)));
        File.WriteAllText(getPath(), JsonSerializer.Serialize(stored, typeInfo));
    }
}
