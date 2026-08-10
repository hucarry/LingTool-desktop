namespace ToolHub.App.Models;

public sealed class AiSettingsView
{
    public bool IsCloudModelEnabled { get; set; }

    public string ApiBase { get; set; } = string.Empty;

    public bool HasApiKey { get; set; }

    public string Model { get; set; } = string.Empty;

    public List<string> SavedApiBases { get; set; } = new();

    public string ActiveProviderId { get; set; } = string.Empty;

    public string ActiveKeyId { get; set; } = string.Empty;

    public List<AiProviderView> Providers { get; set; } = new();
}

public sealed class AiProviderView
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string ApiBase { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public List<AiApiKeyView> ApiKeys { get; set; } = new();

    public List<string> Models { get; set; } = new();
}

public sealed class AiApiKeyView
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public string MaskedValue { get; set; } = string.Empty;

    public bool HasValue { get; set; }

    public List<string> Models { get; set; } = new();
}

public sealed class AiChatMessage
{
    public string Role { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;
}

public sealed class AiConnectionTestResult
{
    public bool Success { get; set; }

    public string Message { get; set; } = string.Empty;

    public List<string> Models { get; set; } = new();
}

public sealed class AiModelTestResult
{
    public bool Success { get; set; }

    public string Text { get; set; } = string.Empty;
}
