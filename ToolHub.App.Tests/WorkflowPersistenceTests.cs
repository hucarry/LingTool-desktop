using System.Text.Json;
using System.Text.Json.Nodes;
using ToolHub.App.Models;
using Xunit;

namespace ToolHub.App.Tests;

public sealed class WorkflowPersistenceTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("workflow-persistence-");
    private string Store(string file) => Path.Combine(root.FullName, "workflows", file);
    private WorkflowService Open() => new(root.FullName, new Registry(root.FullName), _ => null);
    public void Dispose()
    {
        for (var i = 0; i < 20 && root.Exists; i++)
        {
            try
            {
                root.Delete(true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }

    private static async Task<JsonElement> Call(WorkflowService service, string action, object? input = null) =>
        (JsonElement)await service.HandleAsync(action, JsonSerializer.SerializeToElement(input ?? new { }), default);

    private static async Task<JsonElement> Finish(WorkflowService service, JsonElement job)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (job.GetProperty("finishedAt").ValueKind == JsonValueKind.Null)
        {
            await Task.Delay(20, timeout.Token);
            job = await Call(service, "status", new { runId = job.GetProperty("runId") });
        }
        return job;
    }

    private static object Flow(int intervalMinutes = 0, string text = "${x}") => new
    {
        id = "flow", name = "flow", intervalMinutes, variables = new { x = "default" },
        steps = new[] { new { id = "a", toolId = "echo", args = new { text } },
            new { id = "b", toolId = "echo", args = new { text = "${steps.a.stdout}-${x}" } } }
    };

    [Fact]
    public async Task ShutdownPreservesLastLiveCheckpoint()
    {
        File.WriteAllText(Path.Combine(root.FullName, "delay.js"), "WScript.Sleep(8000);");
        string? runId;
        using (var service = Open())
        {
            var steps = new object[] { new { id = "first", toolId = "echo", args = new { text = "saved" } },
                new { id = "second", toolId = "delay", dependsOn = new[] { "first" } } };
            await Call(service, "save", new { id = "live", name = "live", steps });
            runId = (await Call(service, "run", new { id = "live" })).GetProperty("runId").GetString();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while ((await Call(service, "status", new { runId })).GetProperty("steps")[1].GetProperty("status").GetString() != "running")
                await Task.Delay(20, timeout.Token);
        }
        using var restart = Open();
        var checkpoint = await Call(restart, "status", new { runId });
        Assert.Equal("interrupted", checkpoint.GetProperty("status").GetString());
        Assert.Equal("saved", checkpoint.GetProperty("steps")[0].GetProperty("stdout").GetString()!.Trim());
        Assert.Equal("interrupted", checkpoint.GetProperty("steps")[1].GetProperty("status").GetString());
        Assert.Empty((await Call(restart, "queue")).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task FullQueueSurvivesRestartAndExplicitClear()
    {
        using (var service = Open())
        {
            await Call(service, "save", Flow());
            await Call(service, "pause");
            await Call(service, "batch", new { id = "flow", items = Enumerable.Repeat(new { }, 100) });
            await Call(service, "clearHistory");
        }
        using (var restart = Open())
        {
            var history = await Call(restart, "history");
            Assert.Equal(100, history.GetArrayLength());
            Assert.All(history.EnumerateArray(), r => Assert.Equal("interrupted", r.GetProperty("status").GetString()));
            await Call(restart, "clearHistory");
        }
        using var reopened = Open();
        Assert.Empty((await Call(reopened, "history")).EnumerateArray());
    }

    [Fact]
    public async Task ReloadArchivesOnceAndExplicitRecoveryReusesSuccessfulOutput()
    {
        using (var service = Open())
        {
            await Call(service, "save", Flow());
            await Call(service, "pause");
            await Call(service, "run", new { id = "flow", variables = new { x = "override" } });
        }
        var path = Store("queue.json");
        var queue = JsonNode.Parse(File.ReadAllText(path))!;
        var run = queue[0]!;
        run["status"] = "running";
        run["steps"]![0]!["status"] = "succeeded";
        run["steps"]![0]!["stdout"] = "cached";
        run["steps"]![1]!["status"] = "running";
        File.WriteAllText(path, queue.ToJsonString());
        var key = new { runId = run["runId"]!.GetValue<string>() };
        using (var restart = Open())
        {
            Assert.Empty((await Call(restart, "queue")).GetProperty("items").EnumerateArray());
            Assert.Equal("interrupted", (await Call(restart, "status", key)).GetProperty("status").GetString());
        }
        // Simulate losing power after history was committed but before queue cleanup.
        File.WriteAllText(path, queue.ToJsonString());
        using var reopened = Open();
        Assert.Single((await Call(reopened, "history")).EnumerateArray());
        var result = await Finish(reopened, await Call(reopened, "recover", key));
        Assert.NotEqual(key.runId, result.GetProperty("runId").GetString());
        Assert.Equal("succeeded", result.GetProperty("status").GetString());
        Assert.Equal("cached-override", result.GetProperty("steps")[1].GetProperty("stdout").GetString()!.Trim());
        Assert.Equal("interrupted", (await Call(reopened, "status", key)).GetProperty("status").GetString());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call(reopened, "recover", new { runId = result.GetProperty("runId") }));
        await Call(reopened, "save", Flow(text: "changed"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call(reopened, "recover", key));
    }

    [Fact]
    public async Task PluginUpgradeBlocksRecoveryEvenForUnstartedStep()
    {
        void Manifest(string version) => File.WriteAllText(Path.Combine(root.FullName, "plugin.json"),
            JsonSerializer.Serialize(new { id = "plugin", name = "plugin", version, runtime = new { type = "command", entry = "demo.js" } }));
        File.WriteAllText(Path.Combine(root.FullName, "demo.js"), "");
        Manifest("1.0");
        string? runId;
        using (var service = Open())
        {
            await Call(service, "save", new { id = "p", name = "test", steps = new[] { new { id = "a", toolId = "plugin" } } });
            await Call(service, "pause");
            runId = (await Call(service, "run", new { id = "p" })).GetProperty("runId").GetString();
        }
        Manifest("2.0");
        using var restart = Open();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call(restart, "recover", new { runId }));
        Assert.Empty((await Call(restart, "queue")).GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData("definitions.json", "[null]")]
    [InlineData("queue.json", "[{\"steps\":null}]")]
    [InlineData("history.json", "[{")]
    public async Task CorruptFileIsQuarantinedWithoutDataLoss(string file, string content)
    {
        Directory.CreateDirectory(Store(""));
        File.WriteAllText(Store(file), content);
        using var service = Open();
        await Call(service, "save", Flow());
        Assert.Equal(content, File.ReadAllText(Assert.Single(Directory.GetFiles(Store(""), file + ".corrupt-*.bak"))));
        Assert.Single((await Call(service, "list")).EnumerateArray());
    }

    [Fact]
    public async Task IntervalRequiresOptInRespectsPauseAndDoesNotCatchUp()
    {
        using var service = Open();
        await Call(service, "save", Flow());
        var later = DateTimeOffset.UtcNow.AddHours(1);
        service.RunScheduled(later);
        Assert.Empty((await Call(service, "history")).EnumerateArray());
        await Call(service, "save", Flow(1));
        await Call(service, "save", Flow(10));
        service.RunScheduled(DateTimeOffset.UtcNow.AddMinutes(2));
        await Call(service, "pause");
        service.RunScheduled(later);
        Assert.Empty((await Call(service, "history")).EnumerateArray());
        await Call(service, "resume");
        service.RunScheduled(later);
        await Finish(service, Assert.Single((await Call(service, "history")).EnumerateArray()));
        service.RunScheduled(later.AddMinutes(5));
        await Call(service, "save", Flow());
        service.RunScheduled(later.AddDays(1));
        Assert.Single((await Call(service, "history")).EnumerateArray());
    }

    [Fact]
    public async Task QueueWriteFailureRejectsWholeBatch()
    {
        using var service = Open();
        await Call(service, "save", Flow());
        Directory.CreateDirectory(Store("queue.json"));
        var error = await Record.ExceptionAsync(() => Call(service, "batch", new { id = "flow", items = new[] { new { }, new { } } }));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Empty((await Call(service, "history")).EnumerateArray());
        Assert.Empty((await Call(service, "queue")).GetProperty("items").EnumerateArray());
    }

    private sealed class Registry(string directory) : IToolRegistry
    {
        public ToolItem GetToolById(string id) => id == "delay" ? new ToolItem
        {
            Id = id, Name = id, Cwd = directory, Valid = true, Type = "command",
            Path = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cscript.exe") : "/bin/sleep",
            ArgsTemplate = OperatingSystem.IsWindows() ? "//nologo delay.js" : "8"
        } : new ToolItem
        {
            Id = id, Name = id, Cwd = directory, Valid = true, Type = "command",
            Path = id == "plugin" ? Path.Combine(directory, "demo.js") :
                OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/echo",
            ArgsTemplate = OperatingSystem.IsWindows() ? "/d /c echo {text}" : "{text}",
            Tags = id == "plugin" ? ["toolhub:plugin"] : []
        };
        public IReadOnlyList<ToolItem> GetTools() => throw new NotSupportedException();
        public ToolItem AddTool(ToolDefinition source) => throw new NotSupportedException();
        public ToolItem UpdateTool(ToolDefinition source) => throw new NotSupportedException();
        public int DeleteTools(IReadOnlyCollection<string> toolIds) => throw new NotSupportedException();
    }
}
