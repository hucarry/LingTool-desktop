namespace ToolHub.App.Configuration;

/// <summary>
/// Configuration options for TerminalManager behavior.
/// </summary>
public sealed class TerminalManagerOptions
{
    /// <summary>
    /// Default number of columns for new terminal sessions.
    /// </summary>
    public int DefaultCols { get; set; } = 120;

    /// <summary>
    /// Default number of rows for new terminal sessions.
    /// </summary>
    public int DefaultRows { get; set; } = 30;

    /// <summary>
    /// Delay after spawning a PTY connection to allow shell initialization.
    /// This ensures the shell is fully started before sending bootstrap commands.
    /// </summary>
    public int ShellInitializationDelayMs { get; set; } = 350;

    /// <summary>
    /// Delay after creating a new terminal before running a tool in it.
    /// This prevents commands from being sent before the terminal is ready.
    /// </summary>
    public int NewTerminalStabilizationDelayMs { get; set; } = 500;

    /// <summary>
    /// Interval at which terminal output is flushed to the frontend.
    /// Lower values provide more real-time feedback but increase message frequency.
    /// </summary>
    public int OutputFlushIntervalMs { get; set; } = 50;

    /// <summary>
    /// Size of the buffer for reading terminal output.
    /// </summary>
    public int OutputBufferSize { get; set; } = 4096;
}
