using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace ToolHub.App;

internal sealed class AiSettingsStore
{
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

            var json = File.ReadAllText(_settingsFilePath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AiSettingsStorage>(json, _jsonOptions)
                ?? CreateDefaultSettings();
            settings.ApiBase = NormalizeApiBase(settings.ApiBase);
            settings.Model = settings.Model?.Trim() ?? string.Empty;
            settings.SavedApiBases = NormalizeSavedApiBases(settings.SavedApiBases, settings.ApiBase);
            return settings;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read AI settings. Falling back to defaults.");
            return CreateDefaultSettings();
        }
    }

    public void SaveSettingsFile(AiSettingsStorage settings)
    {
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
        File.WriteAllText(_settingsFilePath, json, Encoding.UTF8);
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
            ApiBase = DefaultApiBases[0],
            Model = "gpt-3.5-turbo",
            SavedApiBases = DefaultApiBases.ToList()
        };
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
        public bool IsCloudModelEnabled { get; set; }

        public string ApiBase { get; set; } = string.Empty;

        public string? ProtectedApiKey { get; set; }

        public string Model { get; set; } = string.Empty;

        public List<string> SavedApiBases { get; set; } = new();
    }
}
