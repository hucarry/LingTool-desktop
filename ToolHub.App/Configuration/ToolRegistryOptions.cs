namespace ToolHub.App.Configuration;

/// <summary>
/// Configuration options for ToolRegistry behavior.
/// </summary>
public sealed class ToolRegistryOptions
{
    /// <summary>
    /// Minimum interval between file system checks for tool configuration changes.
    /// Prevents excessive I/O when multiple GetTools() calls happen in quick succession.
    /// </summary>
    public TimeSpan MinReloadInterval { get; set; } = TimeSpan.FromSeconds(1);
}
