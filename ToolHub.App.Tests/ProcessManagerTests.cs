using ToolHub.App;
using ToolHub.App.Models;
using ToolHub.App.Runtime;

namespace ToolHub.App.Tests;

public sealed class ProcessManagerTests
{
    [Fact]
    public async Task StartRun_ShouldExecuteProcessAndCaptureOutput()
    {
        var sentMessages = new List<object>();
        using var processManager = new ProcessManager(msg =>
        {
            lock (sentMessages)
            {
                sentMessages.Add(msg);
            }
        });

        var tool = new RunnableTool { Id = "test-tool", Name = "Test Tool", Type = "command" };
        var command = new ResolvedRunCommand
        {
            ToolType = "command",
            CommandPath = "cmd.exe",
            WorkingDirectory = AppContext.BaseDirectory,
            Arguments = new[] { "/c", "echo HelloFromTest" }
        };

        var runInfo = processManager.StartRun(tool, command);
        Assert.NotNull(runInfo);
        Assert.Equal("running", runInfo.Status);

        var start = DateTime.UtcNow;
        var success = false;
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(5))
        {
            lock (sentMessages)
            {
                if (sentMessages.Any(m => m is RunStatusMessage status && status.Run.Status == "exited"))
                {
                    success = true;
                    break;
                }
            }
            await Task.Delay(50);
        }

        Assert.True(success, "Process did not exit in time or exit status was not sent.");

        lock (sentMessages)
        {
            Assert.Contains(sentMessages, m => m is RunStartedMessage);
            Assert.Contains(sentMessages, m => m is LogMessage log && log.Line.Contains("HelloFromTest"));
            Assert.Contains(sentMessages, m => m is RunStatusMessage status && status.Run.Status == "exited" && status.Run.ExitCode == 0);
        }
    }

    [Fact]
    public void StartRun_ShouldReportError_WhenCommandDoesNotExist()
    {
        var sentMessages = new List<object>();
        using var processManager = new ProcessManager(msg =>
        {
            lock (sentMessages)
            {
                sentMessages.Add(msg);
            }
        });

        var tool = new RunnableTool { Id = "test-tool-fail", Name = "Fail Tool", Type = "command" };
        var command = new ResolvedRunCommand
        {
            ToolType = "command",
            CommandPath = "non-existent-executable-file.exe",
            WorkingDirectory = AppContext.BaseDirectory,
            Arguments = Array.Empty<string>()
        };

        var runInfo = processManager.StartRun(tool, command);
        Assert.NotNull(runInfo);
        Assert.Equal("failed", runInfo.Status);

        lock (sentMessages)
        {
            Assert.Contains(sentMessages, m => m is ErrorMessage);
            Assert.Contains(sentMessages, m => m is RunStatusMessage status && status.Run.Status == "failed");
        }
    }

    [Fact]
    public async Task StopRun_ShouldTerminateRunningProcess()
    {
        var sentMessages = new List<object>();
        using var processManager = new ProcessManager(msg =>
        {
            lock (sentMessages)
            {
                sentMessages.Add(msg);
            }
        });

        var tool = new RunnableTool { Id = "test-tool-stop", Name = "Stop Tool", Type = "command" };
        var command = new ResolvedRunCommand
        {
            ToolType = "command",
            CommandPath = "ping.exe",
            WorkingDirectory = AppContext.BaseDirectory,
            Arguments = new[] { "127.0.0.1", "-n", "10" }
        };

        var runInfo = processManager.StartRun(tool, command);
        Assert.NotNull(runInfo);
        Assert.Equal("running", runInfo.Status);

        var stopped = await processManager.StopRunAsync(runInfo.RunId);
        Assert.True(stopped);

        var start = DateTime.UtcNow;
        var success = false;
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(5))
        {
            lock (sentMessages)
            {
                if (sentMessages.Any(m => m is RunStatusMessage status && status.Run.Status == "stopped"))
                {
                    success = true;
                    break;
                }
            }
            await Task.Delay(50);
        }

        Assert.True(success, "Process was not stopped in time.");

        lock (sentMessages)
        {
            Assert.Contains(sentMessages, m => m is RunStatusMessage status && status.Run.Status == "stopped");
        }
    }
}
