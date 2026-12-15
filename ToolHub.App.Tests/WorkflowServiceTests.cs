using System.Text.Json;
using ToolHub.App.Models;
using Xunit;

namespace ToolHub.App.Tests;

public sealed class WorkflowServiceTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("toolhub-flow-");
    private readonly WorkflowService service;
    private readonly Registry registry;

    public WorkflowServiceTests()
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(Path.Combine(root.FullName, "echo.js"), "WScript.Echo(WScript.Arguments.Item(0));");
            File.WriteAllText(Path.Combine(root.FullName, "delay.js"), """
                var fs = new ActiveXObject("Scripting.FileSystemObject");
                fs.CreateTextFile("started").Close();
                WScript.Sleep(Number(WScript.Arguments.Item(0)));
                fs.CreateTextFile("finished").Close();
                """);
            File.WriteAllText(Path.Combine(root.FullName, "large.js"), """
                var line = new Array(1025).join('a');
                for(var i=0; i<100; i++){ WScript.StdOut.Write(line); WScript.StdErr.Write(line); }
                """);
        }
        else
        {
            File.WriteAllText(Path.Combine(root.FullName, "delay.sh"), "touch started; sleep 1; touch finished");
            File.WriteAllText(Path.Combine(root.FullName, "large.sh"), "printf '%0102400d' 1; printf '%0102400d' 1 >&2");
        }
        registry = new(root.FullName);
        service = new(root.FullName, registry, _ => throw new InvalidOperationException());
    }

    public void Dispose()
    {
        service.Dispose();
        root.Delete(true);
    }

    private async Task<JsonElement> Call(string action, object? input = null, WorkflowService? host = null) =>
        (JsonElement)await (host ?? service).HandleAsync(action, JsonSerializer.SerializeToElement(input ?? new { }), default);

    private async Task<JsonElement> Finish(JsonElement run)
    {
        var runId = run.GetProperty("runId").GetString();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        do
        {
            await Task.Delay(25, deadline.Token);
            run = await Call("status", new { runId });
        } while (run.GetProperty("finishedAt").ValueKind == JsonValueKind.Null);
        return run;
    }

    [Fact]
    public async Task SaveImportDeleteAndReloadAreIsolated()
    {
        var flow = await Call("save", new { name = "示例", steps = new[] { new { id = "a", toolId = "echo" } } });
        var id = flow.GetProperty("id").GetString();
        var copy = await Call("import", await Call("export", new { id }));
        Assert.NotEqual(id, copy.GetProperty("id").GetString());
        await Call("delete", new { id });
        using var reload = new WorkflowService(root.FullName, registry, _ => null);
        Assert.Equal(copy.ToString(), (await Call("list", host: reload))[0].ToString());
        Assert.Empty((await Call("history")).EnumerateArray());
    }

    [Theory]
    [InlineData("a", "echo", "x", 1)]
    [InlineData("unknown", "echo", "x", 1)]
    [InlineData("b", "unregistered", "x", 1)]
    [InlineData("b", "echo", "${missing}", 1)]
    [InlineData("b", "echo", "x", 0)]
    public async Task RejectInvalidPlansBeforeWriting(string dependency, string toolId, string text, int timeoutSeconds)
    {
        var steps = new object[] { new { id = "a", toolId, dependsOn = new[] { dependency }, args = new { text }, timeoutSeconds },
            new { id = "b", toolId = "echo" } };
        await Assert.ThrowsAsync<ArgumentException>(() => Call("save", new { name = "invalid", steps }));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "workflows")));
    }

    [Fact]
    public async Task ExecutesDependenciesAndExpandsOutputAndOverrides()
    {
        var steps = new object[] {
            new { id = "b", toolId = "echo", dependsOn = new[] { "a" }, args = new { text = "got-${steps.a.stdout}" } },
            new { id = "a", toolId = "echo", args = new { text = "${vars.message}" } } };
        await Call("save", new { id = "demo", name = "demo", variables = new { message = "default" }, steps });
        var result = await Finish(await Call("run", new { id = "demo", variables = new { message = "hello world" } }));
        Assert.Equal("succeeded", result.GetProperty("status").GetString());
        Assert.Equal("got-hello world", result.GetProperty("steps")[1].GetProperty("stdout").GetString()!.Trim());
        using var reload = new WorkflowService(root.FullName, registry, _ => null);
        Assert.Single((await Call("history", host: reload)).EnumerateArray());
        await Call("clearHistory");
        Assert.Empty((await Call("history")).EnumerateArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetriesRespectFailurePolicy(bool continueOnError)
    {
        var steps = new object[] { new { id = "a", toolId = "fail", retries = 1, continueOnError },
            new { id = "b", toolId = "echo", args = new { text = "ok" } }, new { id = "c", toolId = "missing", enabled = false } };
        await Call("save", new { id = "demo", name = "demo", steps });
        var result = await Finish(await Call("run", new { id = "demo" }));
        Assert.Equal("failed", result.GetProperty("status").GetString());
        var log = result.GetProperty("steps");
        Assert.Equal(2, log[0].GetProperty("attempts").GetInt32());
        Assert.Equal(7, log[0].GetProperty("exitCode").GetInt32());
        Assert.Equal(continueOnError ? "succeeded" : "skipped", log[1].GetProperty("status").GetString());
        Assert.Equal("skipped", log[2].GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationTimeoutAndDuplicateGuard(bool cancel)
    {
        var steps = new[] { new { id = "wait", toolId = "wait", timeoutSeconds = cancel ? 30 : 1 } };
        await Call("save", new { id = "demo", name = "demo", steps });
        var run = await Call("run", new { id = "demo" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call("run", new { id = "demo" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call("delete", new { id = "demo" }));
        if (cancel) await Call("cancel", new { runId = run.GetProperty("runId") });
        var result = await Finish(run);
        Assert.Equal(cancel ? "cancelled" : "failed", result.GetProperty("status").GetString());
        if (!cancel) Assert.Equal("timedOut", result.GetProperty("steps")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task BatchIsAtomicAndResumesInOrderWithSeparateVariables()
    {
        var steps = new object[] {
            new { id = "a", toolId = "echo", args = new { text = "${key}" } },
            new { id = "b", toolId = "echo", args = new { text = "${a.stdout}-${a.exitCode}" } },
            new { id = "c", toolId = "echo", args = new { text = "${b.stdout}-end" } } };
        await Call("save", new { id = "chain", name = "Chain", variables = new { key = "default" }, steps });
        await Call("pause");
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Call("batch", new { items = new[] {
            new { workflowId = "chain" }, new { workflowId = "missing" } } }));
        Assert.Empty((await Call("queue")).GetProperty("items").EnumerateArray());
        var items = new[] { "one", "two", "three" }.Select(key => new { variables = new { key } });
        var batch = await Call("batch", new { id = "chain", items });
        Assert.All(batch.EnumerateArray(), job => Assert.Equal("queued", job.GetProperty("status").GetString()));
        await Call("cancel", new { runId = batch[1].GetProperty("runId") });
        Assert.Equal("cancelled", (await Finish(batch[1])).GetProperty("status").GetString());
        await Call("resume");
        var last = await Finish(batch[2]);
        var first = await Finish(batch[0]);
        Assert.True(first.GetProperty("finishedAt").GetDateTimeOffset() <= last.GetProperty("finishedAt").GetDateTimeOffset());
        Assert.Equal("one-0-end", first.GetProperty("steps")[2].GetProperty("stdout").GetString()!.Trim());
        Assert.Equal("three-0-end", last.GetProperty("steps")[2].GetProperty("stdout").GetString()!.Trim());
        Assert.Empty((await Call("queue")).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task RetryUsesSavedInputAndPreservesFailedRun()
    {
        await Call("save", new { id = "x", name = "x", steps = new[] { new { id = "s", toolId = "fail" } } });
        var failed = await Finish(await Call("run", new { id = "x", variables = new { key = "original" } }));
        await Call("save", new { id = "x", name = "x", variables = new { key = "new" },
            steps = new[] { new { id = "s", toolId = "echo", args = new { text = "${key}" } } } });
        var retry = await Finish(await Call("retry", new { runId = failed.GetProperty("runId") }));
        Assert.Equal("original", retry.GetProperty("steps")[0].GetProperty("stdout").GetString()!.Trim());
        Assert.Equal(2, (await Call("history")).GetArrayLength());
    }

    [Fact]
    public async Task PausingActiveJobHoldsTheNextStep()
    {
        var steps = new object[] { new { id = "a", toolId = "short" },
            new { id = "b", toolId = "echo", args = new { text = "done" } } };
        await Call("save", new { id = "pause", name = "x", steps });
        var run = await Call("run", new { id = "pause" });
        var key = new { runId = run.GetProperty("runId") };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while ((await Call("status", key)).GetProperty("steps")[0].GetProperty("status").GetString() != "running")
            await Task.Delay(15, deadline.Token);
        await Call("pause", key);
        JsonElement state;
        do
        {
            await Task.Delay(25, deadline.Token);
            state = await Call("status", key);
        } while (state.GetProperty("steps")[0].GetProperty("status").GetString() != "succeeded");
        Assert.Equal("paused", state.GetProperty("status").GetString());
        Assert.Equal("pending", state.GetProperty("steps")[1].GetProperty("status").GetString());
        await Call("resume", key);
        Assert.Equal("succeeded", (await Finish(run)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task CancelStopsAnAlreadyStartedProcess()
    {
        var steps = new[] { new { id = "a", toolId = "marker" }, new { id = "b", toolId = "fail" } };
        await Call("save", new { id = "x", name = "x", steps });
        var job = await Call("run", new { id = "x" });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!File.Exists(Path.Combine(root.FullName, "started"))) await Task.Delay(10, deadline.Token);
        await Call("cancel", new { runId = job.GetProperty("runId") });
        var result = await Finish(job);
        Assert.Equal("cancelled", result.GetProperty("steps")[0].GetProperty("status").GetString());
        Assert.Equal("skipped", result.GetProperty("steps")[1].GetProperty("status").GetString());
        await Task.Delay(1100, deadline.Token);
        Assert.False(File.Exists(Path.Combine(root.FullName, "finished")));
    }

    [Fact]
    public async Task BothOutputStreamsAreDrainedBeyondRetentionLimit()
    {
        var steps = new[] { new { id = "a", toolId = "large" } };
        await Call("save", new { id = "x", name = "x", steps });
        var result = await Finish(await Call("run", new { id = "x" }));
        var log = result.GetProperty("steps")[0];
        Assert.Equal("succeeded", log.GetProperty("status").GetString());
        Assert.True(log.GetProperty("truncated").GetBoolean());
        Assert.Equal(16384, log.GetProperty("stdout").GetString()!.Length);
        Assert.Equal(16384, log.GetProperty("stderr").GetString()!.Length);
    }

    private sealed class Registry(string directory) : IToolRegistry
    {
        public ToolItem? GetToolById(string id)
        {
            var windows = OperatingSystem.IsWindows();
            var (path, template) = id switch
            {
                "echo" => windows ? ("cscript.exe", "//nologo echo.js {text}") : ("/bin/echo", "{text}"),
                "fail" => windows ? ("cmd.exe", "/d /c exit 7") : ("/bin/sh", "-c \"exit 7\""),
                "large" => windows ? ("cscript.exe", "//nologo large.js") : ("/bin/sh", "large.sh"),
                "marker" => windows ? ("cscript.exe", "//nologo delay.js 1000") : ("/bin/sh", "delay.sh"),
                "short" => windows ? ("cscript.exe", "//nologo delay.js 1000") : ("/bin/sleep", "1"),
                "wait" => windows ? ("cscript.exe", "//nologo delay.js 10000") : ("/bin/sleep", "10"),
                _ => ("", "")
            };
            return path == "" ? null : new ToolItem { Id = id, Name = id, Valid = true, Cwd = directory,
                Type = "command", Path = windows ? Path.Combine(Environment.SystemDirectory, path) : path, ArgsTemplate = template };
        }
        public IReadOnlyList<ToolItem> GetTools() => [GetToolById("echo")!];
        public ToolItem AddTool(ToolDefinition source) => throw new NotSupportedException();
        public ToolItem UpdateTool(ToolDefinition source) => throw new NotSupportedException();
        public int DeleteTools(IReadOnlyCollection<string> toolIds) => throw new NotSupportedException();
    }
}
