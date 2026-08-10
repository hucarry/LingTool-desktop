using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed class AiSettingsService : IAiSettingsService
{
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly HttpClient _httpClient;
    private readonly ILogger<AiSettingsService> _logger;
    private readonly AiSettingsStore _store;
    private readonly object _syncRoot = new();

    public AiSettingsService(
        IHttpClientFactory httpClientFactory,
        JsonSerializerOptions jsonOptions,
        ILogger<AiSettingsService> logger,
        string? settingsFilePath = null)
    {
        _jsonOptions = jsonOptions;
        _logger = logger;
        _httpClient = httpClientFactory.CreateClient("AiClient");
        _store = new AiSettingsStore(settingsFilePath, jsonOptions, logger);
    }

    public AiSettingsView GetSettingsView()
    {
        lock (_syncRoot)
        {
            return ToView(_store.ReadSettings());
        }
    }

    public AiSettingsView SaveSettings(SaveAiSettingsRequest request)
    {
        lock (_syncRoot)
        {
            var current = _store.ReadSettings();
            current.IsCloudModelEnabled = request.IsCloudModelEnabled;
            if (request.Providers is not null)
            {
                ApplyProviderSettings(current, request);
            }
            else
            {
                ApplyLegacySettings(current, request);
            }

            _store.SaveSettingsFile(current);
            return ToView(_store.ReadSettings());
        }
    }

    public async Task<AiConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var settings = _store.ReadSettings();
        try
        {
            var endpoint = BuildEndpoint(settings, "models");
            using var request = CreateRequest(settings, HttpMethod.Get, endpoint);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return new AiConnectionTestResult
                {
                    Success = false,
                    Message = BuildHttpErrorMessage(settings, response, body)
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

    public async Task<AiModelTestResult> TestModelAsync(string? model, CancellationToken cancellationToken = default)
    {
        var settings = _store.ReadSettings();
        var selectedModel = NormalizeOptional(model) ?? settings.Model;

        try
        {
            var endpoint = BuildEndpoint(settings, "chat/completions");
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
            using var request = CreateJsonRequest(settings, HttpMethod.Post, endpoint, payload);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return new AiModelTestResult
                {
                    Success = false,
                    Text = $"调用该模型失败: {BuildHttpErrorMessage(settings, response, body)}"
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

    public async Task SendChatAsync(
        IReadOnlyList<AiChatMessage> messages,
        Action<string> onChunk,
        CancellationToken cancellationToken = default)
    {
        var settings = _store.ReadSettings();
        var endpoint = BuildEndpoint(settings, "chat/completions");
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

        using var request = CreateJsonRequest(settings, HttpMethod.Post, endpoint, payload);
        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken
        );

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException(BuildHttpErrorMessage(settings, response, body));
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                break;
            }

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

    private AiSettingsView ToView(AiSettingsStore.AiSettingsStorage settings)
    {
        var activeProvider = GetActiveProvider(settings);
        var activeKey = GetActiveKey(settings, activeProvider);
        return new AiSettingsView
        {
            IsCloudModelEnabled = settings.IsCloudModelEnabled,
            ApiBase = activeProvider.ApiBase,
            HasApiKey = !string.IsNullOrWhiteSpace(activeKey?.ProtectedApiKey),
            Model = settings.Model,
            SavedApiBases = settings.SavedApiBases.ToList(),
            ActiveProviderId = activeProvider.Id,
            ActiveKeyId = activeKey?.Id ?? string.Empty,
            Providers = settings.Providers.Select(provider => new AiProviderView
            {
                Id = provider.Id,
                Name = provider.Name,
                ApiBase = provider.ApiBase,
                IsEnabled = provider.IsEnabled,
                Models = provider.Models.ToList(),
                ApiKeys = provider.ApiKeys.Select(key =>
                {
                    var plainText = _store.UnprotectSecret(key.ProtectedApiKey);
                    return new AiApiKeyView
                    {
                        Id = key.Id,
                        Name = key.Name,
                        IsEnabled = key.IsEnabled,
                        HasValue = !string.IsNullOrWhiteSpace(key.ProtectedApiKey),
                        MaskedValue = MaskSecret(plainText, key.ProtectedApiKey),
                        Models = key.Models.ToList()
                    };
                }).ToList()
            }).ToList()
        };
    }

    private static string MaskSecret(string? plainText, string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return string.Empty;
        }

        if (string.IsNullOrEmpty(plainText))
        {
            return "********";
        }

        return plainText.Length <= 4 ? "********" : $"********{plainText[^4..]}";
    }

    private static AiSettingsStore.AiProviderStorage GetActiveProvider(
        AiSettingsStore.AiSettingsStorage settings)
    {
        return settings.Providers.FirstOrDefault(provider =>
            string.Equals(provider.Id, settings.ActiveProviderId, StringComparison.OrdinalIgnoreCase))
            ?? settings.Providers.First();
    }

    private static AiSettingsStore.AiApiKeyStorage? GetActiveKey(
        AiSettingsStore.AiSettingsStorage settings,
        AiSettingsStore.AiProviderStorage provider)
    {
        return provider.ApiKeys.FirstOrDefault(key =>
            string.Equals(key.Id, settings.ActiveKeyId, StringComparison.OrdinalIgnoreCase));
    }

    private static void ApplyProviderSettings(
        AiSettingsStore.AiSettingsStorage current,
        SaveAiSettingsRequest request)
    {
        var existingProviders = current.Providers.ToDictionary(provider => provider.Id, StringComparer.OrdinalIgnoreCase);
        var providers = new List<AiSettingsStore.AiProviderStorage>();
        foreach (var input in request.Providers ?? [])
        {
            var providerId = NormalizeOptional(input.Id);
            if (providerId is null || providers.Any(provider =>
                string.Equals(provider.Id, providerId, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            existingProviders.TryGetValue(providerId, out var existingProvider);
            var apiBase = NormalizeApiBase(input.ApiBase ?? existingProvider?.ApiBase);
            var canReuseExistingKeys = existingProvider is null
                || HasSameCredentialAuthority(existingProvider.ApiBase, apiBase);
            var existingKeys = (existingProvider?.ApiKeys ?? [])
                .ToDictionary(key => key.Id, StringComparer.OrdinalIgnoreCase);
            var keys = new List<AiSettingsStore.AiApiKeyStorage>();
            foreach (var keyInput in input.ApiKeys ?? [])
            {
                var keyId = NormalizeOptional(keyInput.Id);
                if (keyId is null || keys.Any(key =>
                    string.Equals(key.Id, keyId, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                existingKeys.TryGetValue(keyId, out var existingKey);
                keys.Add(new AiSettingsStore.AiApiKeyStorage
                {
                    Id = keyId,
                    Name = NormalizeOptional(keyInput.Name) ?? keyId,
                    IsEnabled = keyInput.IsEnabled ?? existingKey?.IsEnabled ?? true,
                    ProtectedApiKey = keyInput.ApiKey is null
                        ? canReuseExistingKeys ? existingKey?.ProtectedApiKey : null
                        : ProtectOptionalSecret(keyInput.ApiKey),
                    Models = NormalizeModels(keyInput.Models ?? existingKey?.Models)
                });
            }

            providers.Add(new AiSettingsStore.AiProviderStorage
            {
                Id = providerId,
                Name = NormalizeOptional(input.Name) ?? providerId,
                ApiBase = apiBase,
                IsEnabled = input.IsEnabled ?? existingProvider?.IsEnabled ?? true,
                ApiKeys = keys,
                Models = NormalizeModels(input.Models ?? existingProvider?.Models)
            });
        }

        if (providers.Count == 0)
        {
            throw new InvalidOperationException("至少需要保留一个 AI 供应商。");
        }

        current.Providers = providers;
        current.ActiveProviderId = ResolveExistingId(request.ActiveProviderId, current.ActiveProviderId, providers.Select(item => item.Id));
        var activeProvider = providers.First(provider =>
            string.Equals(provider.Id, current.ActiveProviderId, StringComparison.OrdinalIgnoreCase));
        current.ActiveKeyId = ResolveExistingId(
            request.ActiveKeyId,
            current.ActiveKeyId,
            activeProvider.ApiKeys.Select(item => item.Id),
            allowEmpty: true);
        current.Model = NormalizeOptional(request.Model)
            ?? activeProvider.Models.FirstOrDefault()
            ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(current.Model)
            && !activeProvider.Models.Contains(current.Model, StringComparer.OrdinalIgnoreCase))
        {
            activeProvider.Models.Add(current.Model);
        }

        current.ApiBase = activeProvider.ApiBase;
        current.ProtectedApiKey = activeProvider.ApiKeys.FirstOrDefault(key =>
            string.Equals(key.Id, current.ActiveKeyId, StringComparison.OrdinalIgnoreCase))?.ProtectedApiKey;
        current.SavedApiBases = NormalizeSavedApiBases(
            request.SavedApiBases ?? providers.Select(provider => provider.ApiBase),
            current.ApiBase);
    }

    private static void ApplyLegacySettings(
        AiSettingsStore.AiSettingsStorage current,
        SaveAiSettingsRequest request)
    {
        var provider = GetActiveProvider(current);
        var previousApiBase = provider.ApiBase;
        provider.ApiBase = NormalizeApiBase(request.ApiBase ?? previousApiBase);
        current.ApiBase = provider.ApiBase;
        current.Model = NormalizeOptional(request.Model) ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(current.Model)
            && !provider.Models.Contains(current.Model, StringComparer.OrdinalIgnoreCase))
        {
            provider.Models.Add(current.Model);
        }

        var activeKey = GetActiveKey(current, provider);
        var authorityChanged = !HasSameCredentialAuthority(previousApiBase, provider.ApiBase);
        if (request.ClearApiKey || (authorityChanged && request.ApiKey is null))
        {
            if (activeKey is not null)
            {
                activeKey.ProtectedApiKey = null;
            }
        }
        else if (request.ApiKey is not null)
        {
            if (activeKey is null)
            {
                activeKey = new AiSettingsStore.AiApiKeyStorage
                {
                    Id = AiSettingsStore.DefaultKeyId,
                    Name = "Default"
                };
                provider.ApiKeys.Add(activeKey);
                current.ActiveKeyId = activeKey.Id;
            }

            activeKey.ProtectedApiKey = ProtectOptionalSecret(request.ApiKey);
        }

        current.ProtectedApiKey = activeKey?.ProtectedApiKey;
        current.SavedApiBases = NormalizeSavedApiBases(request.SavedApiBases, current.ApiBase);
    }

    private static string? ProtectOptionalSecret(string value)
    {
        var normalized = value.Trim();
        return normalized.Length == 0 ? null : AiSettingsStore.ProtectSecret(normalized);
    }

    private static List<string> NormalizeModels(IEnumerable<string>? models)
    {
        return (models ?? [])
            .Select(NormalizeOptional)
            .Where(model => model is not null)
            .Select(model => model!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ResolveExistingId(
        string? requested,
        string current,
        IEnumerable<string> availableIds,
        bool allowEmpty = false)
    {
        var ids = availableIds.ToList();
        var requestedId = NormalizeOptional(requested);
        var selected = ids.FirstOrDefault(id => string.Equals(id, requestedId, StringComparison.OrdinalIgnoreCase))
            ?? ids.FirstOrDefault(id => string.Equals(id, current, StringComparison.OrdinalIgnoreCase))
            ?? ids.FirstOrDefault();
        if (selected is null && !allowEmpty)
        {
            throw new InvalidOperationException("当前 AI 配置引用了不存在的项目。");
        }

        return selected ?? string.Empty;
    }

    private static string NormalizeApiBase(string? value)
    {
        var normalized = NormalizeOptional(value) ?? "https://api.openai.com/v1";
        return normalized.TrimEnd('/');
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static List<string> NormalizeSavedApiBases(IEnumerable<string>? values, string currentApiBase)
    {
        var result = new List<string>();
        var defaults = new[]
        {
            "https://api.openai.com/v1",
            "https://api.deepseek.com/v1",
            "https://dashscope.aliyuncs.com/compatible-mode/v1"
        };
        foreach (var value in (values ?? defaults).Append(currentApiBase))
        {
            var normalized = NormalizeOptional(value)?.TrimEnd('/');
            if (normalized is not null && !result.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    private static bool HasSameCredentialAuthority(string currentApiBase, string nextApiBase)
    {
        return Uri.TryCreate(currentApiBase, UriKind.Absolute, out var current)
            && Uri.TryCreate(nextApiBase, UriKind.Absolute, out var next)
            && string.Equals(current.Scheme, next.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(current.IdnHost, next.IdnHost, StringComparison.OrdinalIgnoreCase)
            && current.Port == next.Port;
    }

    private static Uri RequireApiBaseUri(AiSettingsStore.AiSettingsStorage settings)
    {
        var baseUrl = NormalizeApiBase(GetActiveProvider(settings).ApiBase);
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException("API 基础地址必须是不含用户信息、查询参数或片段的绝对地址。");
        }

        var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isLoopbackHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && uri.IsLoopback;
        if (!isHttps && !isLoopbackHttp)
        {
            throw new InvalidOperationException("远程 AI 供应商必须使用 HTTPS；HTTP 仅允许本机回环地址。");
        }

        return new Uri($"{uri.GetLeftPart(UriPartial.Path).TrimEnd('/')}/", UriKind.Absolute);
    }

    private static string BuildEndpoint(
        AiSettingsStore.AiSettingsStorage settings,
        string relativePath)
    {
        return new Uri(RequireApiBaseUri(settings), relativePath).AbsoluteUri;
    }

    private HttpRequestMessage CreateJsonRequest(
        AiSettingsStore.AiSettingsStorage settings,
        HttpMethod method,
        string url,
        object payload)
    {
        var request = CreateRequest(settings, method, url);
        var json = JsonSerializer.Serialize(payload, _jsonOptions);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private HttpRequestMessage CreateRequest(AiSettingsStore.AiSettingsStorage settings, HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        var provider = GetActiveProvider(settings);
        var apiKey = _store.UnprotectSecret(GetActiveKey(settings, provider)?.ProtectedApiKey);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        return request;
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

    private string BuildHttpErrorMessage(
        AiSettingsStore.AiSettingsStorage settings,
        HttpResponseMessage response,
        string body)
    {
        var details = ExtractOpenAiError(body);
        if (string.IsNullOrWhiteSpace(details))
        {
            details = response.ReasonPhrase ?? "上游服务返回错误";
        }

        var provider = GetActiveProvider(settings);
        var apiKey = _store.UnprotectSecret(GetActiveKey(settings, provider)?.ProtectedApiKey);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            details = details.Replace(apiKey, "[REDACTED]", StringComparison.Ordinal);
        }

        details = details.Trim();
        if (details.Length > 512)
        {
            details = $"{details[..512]}...";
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
}
