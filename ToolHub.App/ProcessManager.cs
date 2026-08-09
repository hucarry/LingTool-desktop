using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ToolHub.App.Configuration;
using ToolHub.App.Models;
using ToolHub.App.Runtime;
using ToolHub.App.Utils;

namespace ToolHub.App;

public sealed class ProcessManager : IProcessManager
{
    private readonly ProcessManagerOptions _options;
    private readonly ConcurrentDictionary<string, RunContext> _runs = new();
    private readonly Action<object> _sendMessage;
    private readonly ILogger<ProcessManager> _logger;

    private bool _disposed;

    public ProcessManager(Action<object> sendMessage, ILogger<ProcessManager>? logger = null)
        : this(sendMessage, new ProcessManagerOptions(), logger)
    {
    }

    public ProcessManager(
        Action<object> sendMessage,
        ProcessManagerOptions options,
        ILogger<ProcessManager>? logger = null)
    {
        _sendMessage = sendMessage;
        _options = options;
        _logger = logger ?? NullLogger<ProcessManager>.Instance;
    }

    public RunInfo StartRun(RunnableTool tool, ResolvedRunCommand resolvedCommand)
    {
        ThrowIfDisposed();

        var run = new RunInfo
        {
            RunId = Guid.NewGuid().ToString("N"),
            ToolId = tool.Id,
            ToolName = tool.Name,
            Status = RunStates.Running,
            StartTime = DateTimeOffset.UtcNow
        };

        var process = new Process
        {
            StartInfo = BuildStartInfo(resolvedCommand),
            EnableRaisingEvents = true
        };

        var context = new RunContext(run, process);
        if (!_runs.TryAdd(run.RunId, context))
        {
            throw new InvalidOperationException(ProcessErrorMessages.RunContextAlreadyExists(run.RunId));
        }

        _logger.LogInformation(
            "Starting tool run {RunId} for {ToolId} ({ToolName}). CommandPath={CommandPath} WorkingDirectory={WorkingDirectory}",
            run.RunId,
            tool.Id,
            tool.Name,
            resolvedCommand.CommandPath,
            resolvedCommand.WorkingDirectory
        );

        HookProcessEvents(context);
        _sendMessage(new RunStartedMessage(ProcessRunUtilities.CloneRun(run)));

        try
        {
            process.Start();
            run.Pid = process.Id;

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to start tool run {RunId} for {ToolId} ({ToolName}).",
                run.RunId,
                tool.Id,
                tool.Name
            );
            lock (context.SyncRoot)
            {
                run.Status = RunStates.Failed;
                run.EndTime = DateTimeOffset.UtcNow;
                run.ExitCode = -1;
            }

            _sendMessage(new ErrorMessage(ProcessErrorMessages.FailedToStartTool(tool.Name), ex.Message));
            _sendMessage(new RunStatusMessage(ProcessRunUtilities.CloneRun(run)));
            ProcessRunUtilities.DisposeProcessSafe(process);
        }

        return ProcessRunUtilities.CloneRun(run);
    }

    public async Task<bool> StopRunAsync(
        string runId,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        if (!_runs.TryGetValue(runId, out var context))
        {
            return false;
        }

        if (!ProcessRunUtilities.IsProcessRunning(context.Process))
        {
            return false;
        }

        _logger.LogInformation("Stopping tool run {RunId}.", runId);
        context.RequestStop();
        await ProcessKiller.KillProcessTreeAsync(context.Process, cancellationToken);
        return true;
    }

    public IReadOnlyList<RunInfo> GetRuns()
    {
        return _runs.Values
            .Select(context => ProcessRunUtilities.CloneRun(context.Run))
            .OrderByDescending(run => run.StartTime)
            .ToList();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        foreach (var context in _runs.Values)
        {
            try
            {
                if (ProcessRunUtilities.IsProcessRunning(context.Process))
                {
                    context.RequestStop();
                    ProcessKiller.KillProcessTreeAsync(context.Process)
                        .Wait(_options.ProcessKillTimeout);
                }
            }
            catch (AggregateException ex)
            {
                _logger.LogWarning(ex, "Error killing process tree during shutdown for RunId {RunId}.", context.Run.RunId);
            }
            catch (TimeoutException)
            {
                _logger.LogWarning("Timeout killing process tree during shutdown for RunId {RunId}.", context.Run.RunId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Unexpected error during process cleanup for RunId {RunId}.", context.Run.RunId);
            }

            ProcessRunUtilities.DisposeProcessSafe(context.Process, _logger);
        }
    }

    private void HookProcessEvents(RunContext context)
    {
        context.Process.OutputDataReceived += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Data))
            {
                return;
            }

            _sendMessage(new LogMessage(
                context.Run.RunId,
                LogChannels.Stdout,
                e.Data,
                DateTimeOffset.UtcNow
            ));
        };

        context.Process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Data))
            {
                return;
            }

            _sendMessage(new LogMessage(
                context.Run.RunId,
                LogChannels.Stderr,
                e.Data,
                DateTimeOffset.UtcNow
            ));
        };

        context.Process.Exited += (_, _) => HandleProcessExited(context);
    }

    private void HandleProcessExited(RunContext context)
    {
        var run = context.Run;

        lock (context.SyncRoot)
        {
            if (run.EndTime is not null)
            {
                return;
            }

            run.EndTime = DateTimeOffset.UtcNow;
            run.ExitCode = ProcessRunUtilities.TryReadExitCode(context.Process);
            run.Status = context.StopRequested
                ? RunStates.Stopped
                : run.ExitCode == 0
                    ? RunStates.Exited
                    : RunStates.Failed;
        }

        _sendMessage(new RunStatusMessage(ProcessRunUtilities.CloneRun(run)));
        _logger.LogInformation(
            "Tool run {RunId} finished with status {Status} and exit code {ExitCode}.",
            run.RunId,
            run.Status,
            run.ExitCode
        );
        ProcessRunUtilities.DisposeProcessSafe(context.Process);
        TrimCompletedRuns();
    }

    private static ProcessStartInfo BuildStartInfo(ResolvedRunCommand command)
    {
        return ProcessStartInfoFactory.Build(command);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(ProcessManager));
        }
    }

    private void TrimCompletedRuns()
    {
        ProcessRunUtilities.TrimCompletedRuns(
            _runs,
            context => context.Run,
            _options.MaxCompletedRunHistory,
            _options.CompletedRunRetention);
        TrimLongRunningProcesses();
    }

    private void TrimLongRunningProcesses()
    {
        var now = DateTimeOffset.UtcNow;
        var longRunningProcesses = _runs
            .Where(pair =>
            {
                var run = pair.Value.Run;
                return run.EndTime is null && (now - run.StartTime) > _options.MaxRunningProcessAge;
            })
            .ToList();

        if (longRunningProcesses.Count == 0)
        {
            return;
        }

        _logger.LogWarning(
            "Found {Count} long-running processes (older than {MaxAge}). These will be logged but not terminated automatically.",
            longRunningProcesses.Count,
            _options.MaxRunningProcessAge
        );

        foreach (var entry in longRunningProcesses)
        {
            var run = entry.Value.Run;
            _logger.LogWarning(
                "Long-running process detected: RunId={RunId}, ToolId={ToolId}, StartTime={StartTime}, Age={Age}",
                run.RunId,
                run.ToolId,
                run.StartTime,
                now - run.StartTime
            );
        }
    }

    private sealed class RunContext
    {
        public RunContext(RunInfo run, Process process)
        {
            Run = run;
            Process = process;
        }

        public RunInfo Run { get; }

        public Process Process { get; }

        public object SyncRoot { get; } = new();

        private int _stopRequested;

        public bool StopRequested => Volatile.Read(ref _stopRequested) == 1;

        public void RequestStop()
        {
            Volatile.Write(ref _stopRequested, 1);
        }
    }
}
