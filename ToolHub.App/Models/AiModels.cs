namespace ToolHub.App.Models;

public sealed class AiSettingsView
{
    public bool IsCloudModelEnabled { get; set; }

    public string ApiBase { get; set; } = string.Empty;

    public bool HasApiKey { get; set; }

    public string Model { get; set; } = string.Empty;

    public List<string> SavedApiBases { get; set; } = new();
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
