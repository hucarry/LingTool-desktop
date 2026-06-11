using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed class AiSettingsService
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
    private readonly HttpClient _httpClient;
    private readonly ILogger<AiSettingsService> _logger;
    private readonly object _syncRoot = new();

    public AiSettingsService(JsonSerializerOptions jsonOptions, ILogger<AiSettingsService> logger)
    {
        _jsonOptions = jsonOptions;
        _logger = logger;
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(45)
        };

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var settingsDirectory = string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(AppContext.BaseDirectory, "user-settings")
            : Path.Combine(appData, "ToolHub");
        _settingsFilePath = Path.Combine(settingsDirectory, "ai-settings.json");
    }

    internal AiSettingsView GetSettingsView()
    {
        lock (_syncRoot)
        {
            return ToView(ReadSettings());
        }
    }

    internal AiSettingsView SaveSettings(SaveAiSettingsRequest request)
    {
        lock (_syncRoot)
        {
            var current = ReadSettings();
            current.IsCloudModelEnabled = request.IsCloudModelEnabled;
            current.ApiBase = NormalizeApiBase(request.ApiBase);
            current.Model = NormalizeOptional(request.Model) ?? string.Empty;
            current.SavedApiBases = NormalizeSavedApiBases(request.SavedApiBases, current.ApiBase);

            if (request.ClearApiKey)
            {
                current.ProtectedApiKey = null;
            }
            else if (request.ApiKey is not null)
            {
                var normalizedKey = request.ApiKey.Trim();
                current.ProtectedApiKey = normalizedKey.Length == 0
                    ? null
                    : ProtectSecret(normalizedKey);
            }

            SaveSettingsFile(current);
            return ToView(current);
        }
    }

    internal async Task<AiConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var settings = ReadSettings();
        try
        {
            var baseUrl = RequireApiBase(settings);
            using var request = CreateRequest(settings, HttpMethod.Get, $"{baseUrl}/models");
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return new AiConnectionTestResult
                {
                    Success = false,
                    Message = BuildHttpErrorMessage(response, body)
                };
            }

            var models = ExtractModels(body);
            return new AiConnectionTestResult
            {
                Success = true,
                Message = $"连接成功，共找到 {models.Count} 个可用模型。",
                Models = models
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI connection test failed.");
            return new AiConnectionTestResult
            {
                Success = false,
                Message = $"连接测试失败: {ex.Message}"
            };
        }
    }

    internal async Task<AiModelTestResult> TestModelAsync(string? model, CancellationToken cancellationToken = default)
    {
        var settings = ReadSettings();
        var selectedModel = NormalizeOptional(model) ?? settings.Model;

        try
        {
            var baseUrl = RequireApiBase(settings);
            if (string.IsNullOrWhiteSpace(selectedModel))
            {
                throw new InvalidOperationException("模型名称不能为空。");
            }

            var payload = new
            {
                model = selectedModel,
                messages = new[]
                {
                    new { role = "user", content = "这是一条连接连通性测试消息，如果收到请只回复：OK" }
                },
                max_tokens = 20
            };
            using var request = CreateJsonRequest(settings, HttpMethod.Post, $"{baseUrl}/chat/completions", payload);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return new AiModelTestResult
                {
                    Success = false,
                    Text = $"调用该模型失败: {BuildHttpErrorMessage(response, body)}"
                };
            }

            var text = ExtractAssistantText(body);
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new InvalidOperationException("未收到标准的大语言模型格式回复。");
            }

            return new AiModelTestResult
            {
                Success = true,
                Text = $"测试通过，成功调用此模型。它的回答片段: \"{TrimForPreview(text)}\""
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI model test failed.");
            return new AiModelTestResult
            {
                Success = false,
                Text = $"调用该模型失败: {ex.Message}"
            };
        }
    }

    internal async Task SendChatAsync(
        IReadOnlyList<AiChatMessage> messages,
        Action<string> onChunk,
        CancellationToken cancellationToken = default)
    {
        var settings = ReadSettings();
        var baseUrl = RequireApiBase(settings);
        if (string.IsNullOrWhiteSpace(settings.Model))
        {
            throw new InvalidOperationException("模型名称不能为空。");
        }

        var sanitizedMessages = messages
            .Where(message => IsSupportedRole(message.Role) && !string.IsNullOrWhiteSpace(message.Content))
            .Select(message => new
            {
                role = message.Role.Trim().ToLowerInvariant(),
                content = message.Content
            })
            .ToList();
        if (sanitizedMessages.Count == 0)
        {
            throw new InvalidOperationException("聊天消息不能为空。");
        }

        var payload = new
        {
            model = settings.Model,
            messages = sanitizedMessages,
            stream = true
        };

        using var request = CreateJsonRequest(settings, HttpMethod.Post, $"{baseUrl}/chat/completions", payload);
        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken
        );

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException(BuildHttpErrorMessage(response, body));
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (!reader.EndOfStream && !cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var data = line[5..].Trim();
            if (string.Equals(data, "[DONE]", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            var chunk = ExtractStreamingChunk(data);
            if (!string.IsNullOrEmpty(chunk))
            {
                onChunk(chunk);
            }
        }
    }

    private AiSettingsStorage ReadSettings()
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

    private void SaveSettingsFile(AiSettingsStorage settings)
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

    private AiSettingsView ToView(AiSettingsStorage settings)
    {
        return new AiSettingsView
        {
            IsCloudModelEnabled = settings.IsCloudModelEnabled,
            ApiBase = settings.ApiBase,
            HasApiKey = !string.IsNullOrWhiteSpace(settings.ProtectedApiKey),
            Model = settings.Model,
            SavedApiBases = settings.SavedApiBases.ToList()
        };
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

    private string RequireApiBase(AiSettingsStorage settings)
    {
        var baseUrl = NormalizeApiBase(settings.ApiBase);
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("API 基础地址必须是 http:// 或 https:// 绝对地址。");
        }

        return baseUrl;
    }

    private HttpRequestMessage CreateJsonRequest(
        AiSettingsStorage settings,
        HttpMethod method,
        string url,
        object payload)
    {
        var request = CreateRequest(settings, method, url);
        var json = JsonSerializer.Serialize(payload, _jsonOptions);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private HttpRequestMessage CreateRequest(AiSettingsStorage settings, HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        var apiKey = UnprotectSecret(settings.ProtectedApiKey);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        return request;
    }

    private static string ProtectSecret(string value)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("AI API key encryption requires Windows DPAPI.");
        }

        var plain = Encoding.UTF8.GetBytes(value);
        var encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    private string? UnprotectSecret(string? protectedValue)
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

    private static List<string> ExtractModels(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("响应格式不正确，缺少 OpenAI 标准的 data 模型字段数组。");
        }

        return data.EnumerateArray()
            .Select(item => item.TryGetProperty("id", out var id) ? id.GetString() : null)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? ExtractAssistantText(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("choices", out var choices)
            || choices.ValueKind != JsonValueKind.Array
            || choices.GetArrayLength() == 0)
        {
            return null;
        }

        var first = choices[0];
        if (!first.TryGetProperty("message", out var message)
            || !message.TryGetProperty("content", out var content))
        {
            return null;
        }

        return content.GetString();
    }

    private static string? ExtractStreamingChunk(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("choices", out var choices)
                || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0)
            {
                return null;
            }

            var first = choices[0];
            if (!first.TryGetProperty("delta", out var delta)
                || !delta.TryGetProperty("content", out var content))
            {
                return null;
            }

            return content.GetString();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string BuildHttpErrorMessage(HttpResponseMessage response, string body)
    {
        var details = ExtractOpenAiError(body);
        if (string.IsNullOrWhiteSpace(details))
        {
            details = string.IsNullOrWhiteSpace(body)
                ? response.ReasonPhrase
                : body;
        }

        return $"HTTP {(int)response.StatusCode}: {details}";
    }

    private static string? ExtractOpenAiError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("error", out var error))
            {
                return null;
            }

            if (error.ValueKind == JsonValueKind.String)
            {
                return error.GetString();
            }

            if (error.TryGetProperty("message", out var message))
            {
                return message.GetString();
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private static string TrimForPreview(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= 30 ? trimmed : $"{trimmed[..30]}...";
    }

    private static bool IsSupportedRole(string role)
    {
        return role.Trim().ToLowerInvariant() is "system" or "user" or "assistant";
    }

    private sealed class AiSettingsStorage
    {
        public bool IsCloudModelEnabled { get; set; }

        public string ApiBase { get; set; } = string.Empty;

        public string? ProtectedApiKey { get; set; }

        public string Model { get; set; } = string.Empty;

        public List<string> SavedApiBases { get; set; } = new();
    }
}
