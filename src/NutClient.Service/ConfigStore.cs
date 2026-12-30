using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NutClient.Core;

namespace NutClient.Service;

public sealed record StoredConfig
{
    public ClientConfig Config { get; set; } = new();

    /// <summary>UPS id -> password, encrypted with DPAPI for the service account.</summary>
    public Dictionary<string, string> Passwords { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(StoredConfig))]
public sealed partial class StoreJson : JsonSerializerContext;

public sealed class ConfigStore
{
    private readonly string _path;
    private readonly ILogger<ConfigStore> _log;

    public ConfigStore(DataDirectory directory, ILogger<ConfigStore> log)
    {
        _path = directory.PathOf("config.json");
        _log = log;
        Current = Load();
    }

    /// <summary>The active configuration including passwords. Never send this to a client.</summary>
    public ClientConfig Current { get; private set; }

    public static ClientConfig WithoutPasswords(ClientConfig config) => config with
    {
        Ups = [.. config.Ups.Select(u => u with { Password = null, HasPassword = !string.IsNullOrEmpty(u.Password) })],
    };

    /// <summary>Stores a validated configuration. A null password keeps the stored one of the same UPS id.</summary>
    public void Save(ClientConfig config)
    {
        var merged = config with
        {
            Ups = [.. config.Ups.Select(u => u with
            {
                Password = u.Password ?? Current.Ups.FirstOrDefault(o => o.Id == u.Id)?.Password,
            })],
        };
        var stored = new StoredConfig
        {
            Config = WithoutPasswords(merged),
            Passwords = merged.Ups.Where(u => !string.IsNullOrEmpty(u.Password)).ToDictionary(u => u.Id, u =>
                Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(u.Password!), null, DataProtectionScope.CurrentUser))),
        };

        var temp = _path + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, stored, StoreJson.Default.StoredConfig);
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, _path, overwrite: true);
        Current = merged;
    }

    private ClientConfig Load()
    {
        if (!File.Exists(_path)) return new ClientConfig();
        try
        {
            var stored = JsonSerializer.Deserialize(File.ReadAllBytes(_path), StoreJson.Default.StoredConfig);
            if (stored?.Config is null) throw new JsonException("Empty file.");
            if (stored.Config.Validate() is { } error) throw new JsonException(error);
            return stored.Config with
            {
                Ups = [.. stored.Config.Ups.Select(u => u with { Password = Unprotect(u.Id, stored.Passwords) })],
            };
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.LogError(e, "The configuration cannot be read; it is kept as config.json.bad");
            try { File.Copy(_path, _path + ".bad", overwrite: true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            return new ClientConfig();
        }
    }

    private string? Unprotect(string id, Dictionary<string, string>? passwords)
    {
        if (passwords is null || !passwords.TryGetValue(id, out var text)) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            _log.LogError(e, "The stored password of {Id} cannot be decrypted", id);
            return null;
        }
    }
}
