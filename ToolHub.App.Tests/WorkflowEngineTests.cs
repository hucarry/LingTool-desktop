using System.Text.Json;
using ToolHub.App.Models;
using Xunit;

namespace ToolHub.App.Tests;

public sealed class WorkflowEngineTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("workflow-engine-");
    private readonly Registry registry;
    private readonly List<WorkflowRun> snapshots = [];

    public WorkflowEngineTests()
    {
        registry = new Registry(root.FullName);
        File.WriteAllText(Path.Combine(root.FullName, "delay.js"), "WScript.Sleep(350);");
    }

    public void Dispose() => root.Delete(true);

    private static WorkflowStep Step(string id, string tool = "ok") => new() { Id = id, ToolId = tool };
    private static WorkflowDefinition Flow(params WorkflowStep[] steps) => new()
    {
        Id = "flow", Name = "test", Steps = steps, Variables = new() { ["env"] = "prod" }
    };

    private Task<WorkflowRun> Run(WorkflowDefinition flow, StepResult[]? saved = null,
        Action<WorkflowRun>? onCheckpoint = null, CancellationToken token = default)
    {
        var plan = WorkflowPlan.Build(flow, registry);
        return new WorkflowRunner(registry, _ => null).ExecuteAsync(new("run", flow.Id, flow.Name, saved ?? []),
            plan, flow.Variables, snapshot =>
            {
                snapshots.Add(snapshot);
                onCheckpoint?.Invoke(snapshot);
                return Task.CompletedTask;
            }, token, flow.MaxParallel);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task BoundedFanOutWaitsForJoin(int limit)
    {
        var flow = Flow(Step("a", "delay"), Step("b", "delay"), Step("c"),
            Step("join") with { DependsOn = ["a", "b", "c"] });
        Assert.Equal(1, flow.MaxParallel);
        var run = await Run(flow with { MaxParallel = limit });
        Assert.Equal("succeeded", run.Status);
        Assert.Equal(limit, snapshots.Max(r => r.Steps.Count(s => s.Status == "running")));
        var join = Assert.Single(snapshots, r => r.Steps[3].Status == "running");
        Assert.All(join.Steps.Take(3), s => Assert.Equal("succeeded", s.Status));
        Assert.Equal("pending", snapshots[0].Steps[1].Status);
        Assert.Equal("succeeded", snapshots[^1].Steps[3].Status);
    }

    [Fact]
    public async Task RetryFinishesBeforeFailureBranchAndPreservesFailure()
    {
        var run = await Run(Flow(
            Step("recover") with { When = "${steps.bad.status} == 'failed'" },
            Step("good") with { When = "${bad.exitCode} == 0" },
            Step("bad", "fail") with { Retries = 2, ContinueOnError = true }) with { MaxParallel = 3 });
        Assert.Equal("failed", run.Status);
        Assert.Equal(3, run.Steps[0].Attempts);
        Assert.Equal("succeeded", run.Steps[1].Status);
        Assert.Equal("skipped", run.Steps[2].Status);
        Assert.Equal(0, run.Steps[2].Attempts);
        Assert.Equal(3, snapshots.Count(r => r.Steps[0].Status == "running"));
    }

    [Fact]
    public async Task ResumeReusesOnlySuccessByIdAndExpandsItsOutput()
    {
        var prior = new StepResult("first", "fail", "") { Status = "succeeded", Stdout = "cached\r\n", Attempts = 2 };
        var run = await Run(Flow(
            Step("second", "echo") with { Args = new() { ["text"] = "${first.stdout}" }, When = "${vars.env} == \"prod\"" },
            Step("first", "fail"), Step("other") with { When = "${steps.second.stdout} != cached" }),
            [new("second", "echo", "") { Status = "failed", Attempts = 3 }, prior]);
        Assert.Equal("succeeded", run.Status);
        Assert.Same(prior, run.Steps[0]);
        Assert.Equal("cached", run.Steps[1].Stdout.Trim());
        Assert.Equal(1, run.Steps[1].Attempts);
        Assert.Equal("skipped", run.Steps[2].Status);
    }

    [Theory]
    [InlineData("${steps.a.status} == succeeded")]
    [InlineData("${vars.unknown} == yes")]
    [InlineData("${vars.env} = prod")]
    [InlineData("${vars.env} == prod || true")]
    public void RejectInvalidConditionsOrCycles(string when) =>
        Assert.Throws<ArgumentException>(() => WorkflowPlan.Build(Flow(Step("a") with { When = when }), registry));

    [Fact]
    public async Task CancellationAtCheckpointDrainsActiveWorkerAndSkipsRemainingWork()
    {
        using var source = new CancellationTokenSource();
        var run = await Run(Flow(Step("a", "delay"), Step("b"), Step("c")) with { MaxParallel = 2 },
            onCheckpoint: snapshot => { if (snapshot.Steps[1].Status == "running") source.Cancel(); }, token: source.Token);
        Assert.Equal("cancelled", run.Status);
        Assert.Equal("cancelled", run.Steps[0].Status);
        Assert.All(run.Steps.Skip(1), s => Assert.Equal("skipped", s.Status));
    }

    [Fact]
    public async Task CheckpointFailureStopsRetryWithoutLosingDiagnostics()
    {
        var run = await Run(Flow(Step("bad", "fail") with { Retries = 1 }, Step("next")),
            onCheckpoint: snapshot =>
            {
                if (snapshot.Steps[0].Status == "failed") throw new IOException("disk full");
            });
        Assert.Equal("failed", run.Status);
        Assert.Contains("disk full", run.Error);
        Assert.Equal("failed", run.Steps[0].Status);
        Assert.Equal(7, run.Steps[0].ExitCode);
        Assert.Equal(1, run.Steps[0].Attempts);
        Assert.Equal("skipped", run.Steps[1].Status);
    }

    [Fact]
    public async Task FailureStopsNewWorkAndDrainsAlreadyStartedSteps()
    {
        var run = await Run(Flow(Step("slow", "delay"), Step("bad", "fail"),
            Step("next") with { DependsOn = ["bad"] }) with { MaxParallel = 2 });
        Assert.Equal("failed", run.Status);
        Assert.Equal("succeeded", run.Steps[0].Status);
        Assert.Equal("failed", run.Steps[1].Status);
        Assert.Equal("skipped", run.Steps[2].Status);
    }

    [Fact]
    public async Task MissingIsolatedPythonMustNotFallBack()
    {
        File.WriteAllText(Path.Combine(root.FullName, "test.py"), "print('unexpected fallback')");
        var flow = Flow(Step("a", "python"));
        var runner = new WorkflowRunner(registry, _ => Path.Combine(root.FullName, "missing-python.exe"));
        var run = await runner.ExecuteAsync(new("run", flow.Id, flow.Name, []), WorkflowPlan.Build(flow, registry),
            flow.Variables, _ => Task.CompletedTask, CancellationToken.None);
        var result = Assert.Single(run.Steps);
        Assert.Equal("failed", result.Status);
        Assert.NotNull(result.Error);
        Assert.Null(result.ExitCode);
    }

    [Fact]
    public async Task DetectVersionChangeAfterCheckpointBeforeLaunch()
    {
        void WriteVersion(string version) => File.WriteAllText(Path.Combine(root.FullName, "plugin.json"),
            JsonSerializer.Serialize(new { id = "plugin", name = "demo", version, runtime = new { type = "command", entry = "delay.js" } }));
        WriteVersion("1.0");
        var run = await Run(Flow(Step("a", "plugin")), onCheckpoint: _ => WriteVersion("2.0"));
        var result = Assert.Single(run.Steps);
        Assert.Equal("1.0", result.PluginVersion);
        Assert.Equal("failed", result.Status);
        Assert.Contains("version changed", result.Error);
        Assert.Null(result.ExitCode);
    }

    private sealed class Registry(string directory) : IToolRegistry
    {
        public ToolItem GetToolById(string toolId)
        {
            var windows = OperatingSystem.IsWindows();
            var (path, args) = toolId switch
            {
                "delay" => windows ? ("cscript.exe", "//nologo delay.js") : ("/bin/sleep", "0.35"),
                "echo" => windows ? ("cmd.exe", "/d /c echo {text}") : ("/bin/echo", "{text}"),
                "fail" => windows ? ("cmd.exe", "/d /c exit 7") : ("/bin/false", ""),
                "python" => (Path.Combine(directory, "test.py"), ""),
                "plugin" => (Path.Combine(directory, "delay.js"), ""),
                _ => windows ? ("cmd.exe", "/d /c exit 0") : ("/bin/true", "")
            };
            return new ToolItem { Id = toolId, Name = toolId, Type = toolId == "python" ? "python" : "command", Valid = true, Cwd = directory,
                Path = windows ? Path.Combine(Environment.SystemDirectory, path) : path, ArgsTemplate = args,
                Tags = toolId == "plugin" ? ["toolhub:plugin"] : [] };
        }
        public IReadOnlyList<ToolItem> GetTools() => throw new NotSupportedException();
        public ToolItem AddTool(ToolDefinition source) => throw new NotSupportedException();
        public ToolItem UpdateTool(ToolDefinition source) => throw new NotSupportedException();
        public int DeleteTools(IReadOnlyCollection<string> toolIds) => throw new NotSupportedException();
    }
}
