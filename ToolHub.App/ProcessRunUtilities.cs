using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ToolHub.App.Models;

namespace ToolHub.App;

internal static class ProcessRunUtilities
{
    internal static bool IsProcessRunning(Process process)
    {
        try
        {
            return !process.HasExited;
        }
        catch (InvalidOperationException)
        {
            // Process has not been started or has already been disposed
            return false;
        }
        catch (NotSupportedException)
        {
            // Process was not started through this object
            return false;
        }
    }

    internal static int? TryReadExitCode(Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            // Process has not exited or has not been started
            return null;
        }
        catch (NotSupportedException)
        {
            // Process was not started through this object
            return null;
        }
    }

    internal static RunInfo CloneRun(RunInfo source)
    {
        return new RunInfo
        {
            RunId = source.RunId,
            ToolId = source.ToolId,
            ToolName = source.ToolName,
            Status = source.Status,
            StartTime = source.StartTime,
            EndTime = source.EndTime,
            ExitCode = source.ExitCode,
            Pid = source.Pid
        };
    }

    internal static void DisposeProcessSafe(Process process, ILogger? logger = null)
    {
        try
        {
            process.Dispose();
        }
        catch (InvalidOperationException ex)
        {
            logger?.LogDebug(ex, "Process dispose failed - process may have already been disposed.");
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Unexpected error while disposing process.");
        }
    }

    internal static void TrimCompletedRuns<TContext>(
        ConcurrentDictionary<string, TContext> runs,
        Func<TContext, RunInfo> getRun,
        int maxCompletedRunHistory,
        TimeSpan completedRunRetention = default)
    {
        var now = DateTimeOffset.UtcNow;

        // Remove stale completed runs (older than retention threshold)
        if (completedRunRetention > TimeSpan.Zero)
        {
            var staleRuns = runs
                .Where(pair =>
                {
                    var run = getRun(pair.Value);
                    return run.EndTime.HasValue && (now - run.EndTime.Value) > completedRunRetention;
                })
                .Select(pair => pair.Key)
                .ToList();

            foreach (var runId in staleRuns)
            {
                runs.TryRemove(runId, out _);
            }
        }

        // Trim by count if still exceeds limit
        var completedEntries = runs
            .Where(pair => getRun(pair.Value).EndTime is not null)
            .OrderBy(pair => getRun(pair.Value).EndTime)
            .ToList();

        if (completedEntries.Count <= maxCompletedRunHistory)
        {
            return;
        }

        var excessCount = completedEntries.Count - maxCompletedRunHistory;
        foreach (var entry in completedEntries.Take(excessCount))
        {
            runs.TryRemove(entry.Key, out _);
        }
    }
}
