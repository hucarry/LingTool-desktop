using ToolHub.App.Models;
using ToolHub.App.Runtime;

namespace ToolHub.App.Tests;

public sealed class AppShutdownCoordinatorTests
{
    [Fact]
    public async Task Shutdown_ShouldCancelBackgroundWorkAndDisposeRuntimeManagers()
    {
        using var supervisor = new BackgroundTaskSupervisor();
        var operationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operationStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminalManager = new StubTerminalManager();
        var processManager = new StubProcessManager();

        Assert.True(supervisor.TryRun(
            "shutdown-test",
            async cancellationToken =>
            {
                operationStarted.SetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                finally
                {
                    operationStopped.SetResult();
                }
            },
            _ => { }
        ));
        await operationStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var coordinator = new AppShutdownCoordinator(supervisor, terminalManager, processManager);
        coordinator.Shutdown();
        coordinator.Shutdown();

        await operationStopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, supervisor.ActiveTaskCount);
        Assert.Equal(1, terminalManager.DisposeCount);
        Assert.Equal(1, processManager.DisposeCount);
    }

    private sealed class StubProcessManager : IProcessManager
    {
        internal int DisposeCount { get; private set; }

        public RunInfo StartRun(RunnableTool tool, ResolvedRunCommand resolvedCommand) => throw new NotSupportedException();

        public Task<bool> StopRunAsync(string runId, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public IReadOnlyList<RunInfo> GetRuns() => [];

        public void Dispose() => DisposeCount++;
    }

    private sealed class StubTerminalManager : ITerminalManager
    {
        internal int DisposeCount { get; private set; }

        public Task<TerminalInfo> StartTerminalAsync(
            string? title = null,
            string? shell = null,
            string? cwd = null,
            string? toolType = null,
            string? runtimePath = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> SendInputAsync(string terminalId, string data, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public void ResizeTerminal(string terminalId, int cols, int rows) { }

        public Task RunToolInTerminalAsync(
            string? terminalId,
            RunnableTool tool,
            ResolvedRunCommand resolvedCommand,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void StopTerminal(string terminalId) { }

        public IEnumerable<TerminalInfo> GetTerminals() => [];

        public void Dispose() => DisposeCount++;
    }
}
