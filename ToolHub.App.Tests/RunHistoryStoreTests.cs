using ToolHub.App.Models;

namespace ToolHub.App.Tests;

public sealed class RunHistoryStoreTests
{
    [Fact]
    public void Upsert_ShouldPersistRunUpdatesAcrossStoreInstances()
    {
        var root = CreateTestDirectory();
        try
        {
            var databasePath = Path.Combine(root, "tools.db");
            var run = new RunInfo
            {
                RunId = "run-1",
                ToolId = "tool-1",
                ToolName = "Tool One",
                Status = RunStates.Running,
                StartTime = DateTimeOffset.UtcNow,
                Pid = 42
            };

            var store = new RunHistoryStore(databasePath);
            store.Upsert(run);
            run.Status = RunStates.Exited;
            run.EndTime = DateTimeOffset.UtcNow;
            run.ExitCode = 0;
            store.Upsert(run);

            var reloaded = new RunHistoryStore(databasePath).GetRecent(10);

            var persisted = Assert.Single(reloaded);
            Assert.Equal(RunStates.Exited, persisted.Status);
            Assert.Equal(0, persisted.ExitCode);
            Assert.Equal(42, persisted.Pid);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Constructor_ShouldMarkPreviouslyRunningProcessAsFailed()
    {
        var root = CreateTestDirectory();
        try
        {
            var databasePath = Path.Combine(root, "tools.db");
            var firstStore = new RunHistoryStore(databasePath);
            firstStore.Upsert(new RunInfo
            {
                RunId = "interrupted",
                ToolId = "tool-1",
                ToolName = "Tool One",
                Status = RunStates.Running,
                StartTime = DateTimeOffset.UtcNow,
                Pid = 99
            });

            var persisted = Assert.Single(new RunHistoryStore(databasePath).GetRecent(10));

            Assert.Equal(RunStates.Failed, persisted.Status);
            Assert.NotNull(persisted.EndTime);
            Assert.Null(persisted.Pid);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTestDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "toolhub-run-history-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
