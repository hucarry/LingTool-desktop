using ToolHub.App;

namespace ToolHub.App.Tests;

public sealed class BackgroundTaskSupervisorTests
{
    [Fact]
    public async Task Shutdown_ShouldCancelAndDrainTrackedOperation()
    {
        using var supervisor = new BackgroundTaskSupervisor();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var accepted = supervisor.TryRun(
            "test-operation",
            async cancellationToken =>
            {
                started.SetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                finally
                {
                    stopped.SetResult();
                }
            },
            _ => { }
        );

        Assert.True(accepted);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        supervisor.Shutdown(TimeSpan.FromSeconds(2));

        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, supervisor.ActiveTaskCount);
        Assert.False(supervisor.TryRun("late-operation", _ => Task.CompletedTask, _ => { }));
    }
}
