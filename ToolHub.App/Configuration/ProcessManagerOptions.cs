namespace ToolHub.App.Configuration;

/// <summary>
/// Configuration options for ProcessManager behavior.
/// </summary>
public sealed class ProcessManagerOptions
{
    /// <summary>
    /// Maximum number of completed run records to keep in memory.
    /// Prevents unbounded memory growth from run history.
    /// </summary>
    public int MaxCompletedRunHistory { get; set; } = 200;

    /// <summary>
    /// Maximum age for a running process before it's logged as long-running.
    /// Does not automatically terminate the process, only logs a warning.
    /// </summary>
    public TimeSpan MaxRunningProcessAge { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Maximum age for completed run records before automatic cleanup.
    /// Completed runs older than this threshold are automatically removed.
    /// </summary>
    public TimeSpan CompletedRunRetention { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Timeout when waiting for a process tree to terminate during shutdown.
    /// </summary>
    public TimeSpan ProcessKillTimeout { get; set; } = TimeSpan.FromSeconds(3);
}
