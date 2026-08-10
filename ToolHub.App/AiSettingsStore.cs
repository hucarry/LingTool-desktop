using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ToolHub.App.Utils;

namespace ToolHub.App;

internal sealed class AiSettingsStore
{
    internal const int CurrentSchemaVersion = 2;
    internal const string DefaultProviderId = "default";
    internal const string DefaultKeyId = "default";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ToolHub.AiSettings.v1");
    private static readonly string[] DefaultApiBases =
    [
        "https://api.openai.com/v1",
        "https://api.deepseek.com/v1",
        "https://dashscope.aliyuncs.com/compatible-mode/v1"
    ];

    private readonly string _settingsFilePath;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ILogger _logger;

    public AiSettingsStore(string? settingsFilePath, JsonSerializerOptions jsonOptions, ILogger logger)
    {
        _jsonOptions = jsonOptions;
        _logger = logger;

        if (settingsFilePath is not null)
        {
            _settingsFilePath = settingsFilePath;
        }
        else
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var settingsDirectory = string.IsNullOrWhiteSpace(appData)
                ? Path.Combine(AppContext.BaseDirectory, "user-settings")
                : Path.Combine(appData, "ToolHub");
            _settingsFilePath = Path.Combine(settingsDirectory, "ai-settings.json");
        }
    }

    public string SettingsFilePath => _settingsFilePath;

    public AiSettingsStorage ReadSettings()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                return CreateDefaultSettings();
            }

            var settings = ReadSettingsFile(_settingsFilePath, out var migrated);
            if (migrated)
            {
                SaveSettingsFile(settings);
            }

            return settings;
        }
        catch (UnsupportedSchemaException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var backupPath = $"{_settingsFilePath}.bak";
            if (File.Exists(backupPath))
            {
                try
                {
                    _logger.LogWarning(ex, "Failed to read AI settings. Recovering from backup.");
                    var recovered = ReadSettingsFile(backupPath, out _);
                    SaveSettingsFile(recovered, createBackup: false);
                    return recovered;
                }
                catch (Exception backupException)
                {
                    _logger.LogWarning(backupException, "Failed to recover AI settings backup.");
                }
            }

            _logger.LogWarning(ex, "Failed to read AI settings. Falling back to defaults.");
            return CreateDefaultSettings();
        }
    }

    public void SaveSettingsFile(AiSettingsStorage settings)
    {
        SaveSettingsFile(settings, createBackup: true);
    }

    private void SaveSettingsFile(AiSettingsStorage settings, bool createBackup)
    {
        NormalizeSettings(settings);

        var directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var writeOptions = new JsonSerializerOptions(_jsonOptions)
        {
            WriteIndented = true
        };
        var json = JsonSerializer.Serialize(settings, writeOptions);
        AtomicFileWriter.WriteAllText(
            _settingsFilePath,
            json,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            createBackup && File.Exists(_settingsFilePath) ? $"{_settingsFilePath}.bak" : null
        );
    }

    private AiSettingsStorage ReadSettingsFile(string path, out bool migrated)
    {
        var json = File.ReadAllText(path, Encoding.UTF8);
        var settings = JsonSerializer.Deserialize<AiSettingsStorage>(json, _jsonOptions)
            ?? throw new JsonException("AI settings root cannot be null.");
        if (settings.SchemaVersion > CurrentSchemaVersion)
        {
            throw new UnsupportedSchemaException(
                $"AI settings schema version {settings.SchemaVersion} is newer than supported version {CurrentSchemaVersion}."
            );
        }

        migrated = settings.SchemaVersion < CurrentSchemaVersion;
        NormalizeSettings(settings);
        return settings;
    }

    private static void NormalizeSettings(AiSettingsStorage settings)
    {
        settings.ApiBase = NormalizeApiBase(settings.ApiBase);
        settings.Model = settings.Model?.Trim() ?? string.Empty;
        settings.SavedApiBases = NormalizeSavedApiBases(settings.SavedApiBases, settings.ApiBase);

        if (settings.Providers is null || settings.Providers.Count == 0)
        {
            var legacyKey = string.IsNullOrWhiteSpace(settings.ProtectedApiKey)
                ? []
                : new List<AiApiKeyStorage>
                {
                    new()
                    {
                        Id = DefaultKeyId,
                        Name = "Default",
                        ProtectedApiKey = settings.ProtectedApiKey
                    }
                };
            settings.Providers =
            [
                new AiProviderStorage
                {
                    Id = DefaultProviderId,
                    Name = "Default",
                    ApiBase = settings.ApiBase,
                    ApiKeys = legacyKey,
                    Models = string.IsNullOrWhiteSpace(settings.Model) ? [] : [settings.Model]
                }
            ];
        }

        settings.Providers = settings.Providers
            .Where(provider => provider is not null)
            .Select(NormalizeProvider)
            .GroupBy(provider => provider.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        if (settings.Providers.Count == 0)
        {
            settings.Providers.Add(new AiProviderStorage
            {
                Id = DefaultProviderId,
                Name = "Default",
                ApiBase = settings.ApiBase,
                Models = string.IsNullOrWhiteSpace(settings.Model) ? [] : [settings.Model]
            });
        }

        var activeProvider = settings.Providers.FirstOrDefault(provider =>
            string.Equals(provider.Id, settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase))
            ?? settings.Providers[0];
        settings.ActiveProviderId = activeProvider.Id;

        var activeKey = activeProvider.ApiKeys.FirstOrDefault(key =>
            string.Equals(key.Id, settings.ActiveKeyId, StringComparison.OrdinalIgnoreCase));
        if (activeKey is null && activeProvider.ApiKeys.Count > 0)
        {
            activeKey = activeProvider.ApiKeys[0];
        }

        settings.ActiveKeyId = activeKey?.Id ?? string.Empty;
        settings.ApiBase = activeProvider.ApiBase;
        settings.ProtectedApiKey = activeKey?.ProtectedApiKey;
        if (!string.IsNullOrWhiteSpace(settings.Model)
            && !activeProvider.Models.Contains(settings.Model, StringComparer.OrdinalIgnoreCase))
        {
            activeProvider.Models.Add(settings.Model);
        }

        settings.SavedApiBases = NormalizeSavedApiBases(
            settings.SavedApiBases.Concat(settings.Providers.Select(provider => provider.ApiBase)),
            settings.ApiBase);
        settings.SchemaVersion = CurrentSchemaVersion;
    }

    public static string ProtectSecret(string value)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("AI API key encryption requires Windows DPAPI.");
        }

        var plain = Encoding.UTF8.GetBytes(value);
        var encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    public string? UnprotectSecret(string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("AI API key decryption requires Windows DPAPI.");
            }

            var encrypted = Convert.FromBase64String(protectedValue);
            var plain = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to decrypt saved AI API key.");
            return null;
        }
    }

    private static AiSettingsStorage CreateDefaultSettings()
    {
        return new AiSettingsStorage
        {
            SchemaVersion = CurrentSchemaVersion,
            ApiBase = DefaultApiBases[0],
            Model = "gpt-3.5-turbo",
            SavedApiBases = DefaultApiBases.ToList(),
            ActiveProviderId = DefaultProviderId,
            Providers =
            [
                new AiProviderStorage
                {
                    Id = DefaultProviderId,
                    Name = "OpenAI",
                    ApiBase = DefaultApiBases[0],
                    Models = ["gpt-3.5-turbo"]
                }
            ]
        };
    }

    private static AiProviderStorage NormalizeProvider(AiProviderStorage provider)
    {
        provider.Id = NormalizeOptional(provider.Id) ?? Guid.NewGuid().ToString("N");
        provider.Name = NormalizeOptional(provider.Name) ?? provider.Id;
        provider.ApiBase = NormalizeApiBase(provider.ApiBase);
        provider.ApiKeys = (provider.ApiKeys ?? [])
            .Where(key => key is not null)
            .Select(key =>
            {
                key.Id = NormalizeOptional(key.Id) ?? Guid.NewGuid().ToString("N");
                key.Name = NormalizeOptional(key.Name) ?? key.Id;
                return key;
            })
            .GroupBy(key => key.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        provider.Models = (provider.Models ?? [])
            .Select(NormalizeOptional)
            .Where(model => model is not null)
            .Select(model => model!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return provider;
    }

    private static string NormalizeApiBase(string? value)
    {
        var normalized = NormalizeOptional(value) ?? DefaultApiBases[0];
        return normalized.TrimEnd('/');
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static List<string> NormalizeSavedApiBases(IEnumerable<string>? values, string currentApiBase)
    {
        var result = new List<string>();
        foreach (var value in (values ?? DefaultApiBases).Append(currentApiBase))
        {
            var normalized = NormalizeOptional(value)?.TrimEnd('/');
            if (normalized is not null && !result.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    public sealed class AiSettingsStorage
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        public bool IsCloudModelEnabled { get; set; }

        public string ApiBase { get; set; } = string.Empty;

        public string? ProtectedApiKey { get; set; }

        public string Model { get; set; } = string.Empty;

        public List<string> SavedApiBases { get; set; } = new();

        public string ActiveProviderId { get; set; } = string.Empty;

        public string ActiveKeyId { get; set; } = string.Empty;

        public List<AiProviderStorage> Providers { get; set; } = new();
    }

    public sealed class AiProviderStorage
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string ApiBase { get; set; } = string.Empty;

        public bool IsEnabled { get; set; } = true;

        public List<AiApiKeyStorage> ApiKeys { get; set; } = new();

        public List<string> Models { get; set; } = new();
    }

    public sealed class AiApiKeyStorage
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public bool IsEnabled { get; set; } = true;

        public string? ProtectedApiKey { get; set; }

        public List<string> Models { get; set; } = new();
    }

    private sealed class UnsupportedSchemaException(string message) : Exception(message);
}
