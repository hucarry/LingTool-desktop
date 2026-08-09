using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ToolHub.App;

internal sealed class BackgroundTaskSupervisor(
    ILogger<BackgroundTaskSupervisor>? logger = null) : IDisposable
{
    private static readonly TimeSpan DefaultShutdownTimeout = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<long, Task> _tasks = new();
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private readonly object _lifecycleGate = new();
    private readonly ILogger<BackgroundTaskSupervisor> _logger =
        logger ?? NullLogger<BackgroundTaskSupervisor>.Instance;

    private long _nextTaskId;
    private int _stopping;

    internal int ActiveTaskCount => _tasks.Count;

    internal bool TryRun(
        string operationName,
        Func<CancellationToken, Task> operation,
        Action<Exception> onError)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(onError);

        lock (_lifecycleGate)
        {
            if (Volatile.Read(ref _stopping) == 1)
            {
                return false;
            }

            var taskId = Interlocked.Increment(ref _nextTaskId);
            var startSignal = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            var task = Task.Run(async () =>
            {
                await startSignal.Task.ConfigureAwait(false);

                try
                {
                    await operation(_lifetimeCancellation.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
                {
                    _logger.LogDebug("Background operation {OperationName} was cancelled.", operationName);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Background operation {OperationName} failed.", operationName);
                    try
                    {
                        onError(ex);
                    }
                    catch (Exception notificationException)
                    {
                        _logger.LogWarning(
                            notificationException,
                            "Failed to report background operation {OperationName} error.",
                            operationName
                        );
                    }
                }
                finally
                {
                    _tasks.TryRemove(taskId, out _);
                }
            });

            _tasks[taskId] = task;
            startSignal.SetResult();
            return true;
        }
    }

    internal void Shutdown(TimeSpan? timeout = null)
    {
        Task[] activeTasks;
        lock (_lifecycleGate)
        {
            if (Interlocked.Exchange(ref _stopping, 1) == 1)
            {
                return;
            }

            activeTasks = _tasks.Values.ToArray();
        }

        _lifetimeCancellation.Cancel();
        if (activeTasks.Length == 0)
        {
            return;
        }

        try
        {
            if (!Task.WaitAll(activeTasks, timeout ?? DefaultShutdownTimeout))
            {
                _logger.LogWarning(
                    "Timed out waiting for {TaskCount} background operations to stop.",
                    activeTasks.Length
                );
            }
        }
        catch (AggregateException ex)
        {
            var unexpected = ex.Flatten().InnerExceptions
                .Where(error => error is not OperationCanceledException)
                .ToArray();
            if (unexpected.Length > 0)
            {
                _logger.LogWarning(
                    new AggregateException(unexpected),
                    "One or more background operations failed during shutdown."
                );
            }
        }
    }

    public void Dispose()
    {
        Shutdown();
        _lifetimeCancellation.Dispose();
    }
}
