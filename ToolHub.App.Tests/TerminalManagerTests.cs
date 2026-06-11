using ToolHub.App;
using ToolHub.App.Models;

namespace ToolHub.App.Tests;

public sealed class TerminalManagerTests
{
    [Fact]
    public async Task StartAndStopTerminal_ShouldWorkAsExpected()
    {
        var sentMessages = new List<object>();
        using var terminalManager = new TerminalManager(msg =>
        {
            lock (sentMessages)
            {
                sentMessages.Add(msg);
            }
        });

        // Start a cmd.exe terminal
        var terminalInfo = await terminalManager.StartTerminalAsync(
            title: "Test Terminal",
            shell: "cmd.exe",
            cwd: AppContext.BaseDirectory
        );

        Assert.NotNull(terminalInfo);
        Assert.Equal("running", terminalInfo.Status);
        Assert.Equal("cmd.exe", terminalInfo.Shell);

        await Task.Delay(150);

        lock (sentMessages)
        {
            Assert.Contains(sentMessages, m => m is TerminalStartedMessage);
        }

        // Send a simple command input (echo HelloTerminal)
        var inputSent = await terminalManager.SendInputAsync(terminalInfo.TerminalId, "echo HelloTerminal\r\n");
        Assert.True(inputSent);

        var start = DateTime.UtcNow;
        var foundOutput = false;
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(5))
        {
            lock (sentMessages)
            {
                if (sentMessages.Any(m => m is TerminalOutputMessage output && output.Data.Contains("HelloTerminal")))
                {
                    foundOutput = true;
                    break;
                }
            }
            await Task.Delay(50);
        }

        Assert.True(foundOutput, "Terminal output did not contain expected data.");

        // Stop the terminal
        terminalManager.StopTerminal(terminalInfo.TerminalId);

        lock (sentMessages)
        {
            Assert.Contains(sentMessages, m => m is TerminalStatusMessage status && status.Terminal.Status == "stopped");
        }
    }
}
