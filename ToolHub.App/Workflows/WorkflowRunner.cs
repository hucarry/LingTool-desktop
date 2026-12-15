using System.Diagnostics;
using System.Text;
using ToolHub.App.Runtime;

namespace ToolHub.App;

internal sealed record StepResult(string Id, string ToolId, string Name)
{
    public string Status { get; init; } = "pending";
    public int Attempts { get; init; }
    public int? ExitCode { get; init; }
    public string Stdout { get; init; } = "";
    public string Stderr { get; init; } = "";
    public bool Truncated { get; init; }
    public string? Error { get; init; }
    public long DurationMs { get; init; }
}

internal sealed record WorkflowRun(string RunId, string WorkflowId, string Name, StepResult[] Steps)
{
    public Dictionary<string, string> Variables { get; init; } = [];
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; init; }
    public string Status { get; init; } = "running";
    public string? Error { get; init; }
}

internal sealed class WorkflowRunner(IToolRegistry registry, Func<string, string?> resolvePython)
{
    public async Task<WorkflowRun> ExecuteAsync(WorkflowRun run, List<PlannedStep> plan,
        Dictionary<string, string> variables, Func<WorkflowRun, Task> checkpoint, CancellationToken token)
    {
        var results = new Dictionary<string, StepResult>();
        var steps = run.Steps.ToArray();
        var failed = false;
        var stop = false;
        for (var i = 0; i < plan.Count; i++)
        {
            var (step, tool) = plan[i];
            var initial = steps[i];
            if (tool is null || stop || token.IsCancellationRequested)
            {
                steps[i] = initial with { Status = "skipped" };
            }
            else
            {
                var watch = new Stopwatch();
                for (var attempt = 1; attempt <= step.Retries + 1; attempt++)
                {
                    steps[i] = initial with { Status = "running", Attempts = attempt };
                    try
                    {
                        await checkpoint(run with { Steps = steps.ToArray() });
                        watch.Start();
                        token.ThrowIfCancellationRequested();
                        // A queued plugin can be disabled or replaced before execution.
                        var registered = WorkflowPlan.Resolve(registry, step);
                        if (registered.Path != tool.Path || registered.Type != tool.Type || registered.Cwd != tool.Cwd ||
                            registered.RuntimePath != tool.RuntimePath || registered.ArgsTemplate != tool.ArgsTemplate ||
                            System.Text.Json.JsonSerializer.Serialize(registered.ArgsSpec) != System.Text.Json.JsonSerializer.Serialize(tool.ArgsSpec))
                            throw new InvalidOperationException($"工具配置已更改，请重新运行 / Tool changed, submit again: {step.ToolId}");
                        var args = step.Args.ToDictionary(p => p.Key,
                            p => (string?)WorkflowPlan.Expand(p.Value, variables, results), StringComparer.OrdinalIgnoreCase);
                        var runtime = tool.Type.Equals("python", StringComparison.OrdinalIgnoreCase)
                            ? resolvePython(tool.Id) : null;
                        var command = RunCommandBuilder.Build(tool, args, runtime);
                        steps[i] = await LaunchAsync(steps[i], command, step.TimeoutSeconds, token);
                    }
                    catch (Exception ex)
                    {
                        steps[i] = steps[i] with { Status = token.IsCancellationRequested ? "cancelled" : "failed", Error = ex.Message };
                    }
                    watch.Stop();
                    if (steps[i].Status == "succeeded" || token.IsCancellationRequested) break;
                }
                steps[i] = steps[i] with { DurationMs = watch.ElapsedMilliseconds };
                if (steps[i].Status != "succeeded")
                {
                    failed = true;
                    stop = !step.ContinueOnError;
                }
            }
            results.Add(step.Id, steps[i]);
        }
        return run with { Steps = steps, FinishedAt = DateTimeOffset.UtcNow,
            Status = token.IsCancellationRequested ? "cancelled" : failed ? "failed" : "succeeded" };
    }

    private static async Task<StepResult> LaunchAsync(StepResult result, ResolvedRunCommand command,
        int seconds, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var process = new Process { StartInfo = ProcessStartInfoFactory.Build(command) };
        token.ThrowIfCancellationRequested();
        process.Start();
        var output = new StringBuilder();
        var error = new StringBuilder();
        var stdout = DrainAsync(process.StandardOutput, output);
        var stderr = DrainAsync(process.StandardError, error);
        var completion = Task.WhenAll(process.WaitForExitAsync(), stdout, stderr);
        try
        {
            await completion.WaitAsync(timeout.Token);
            return result with { Status = process.ExitCode == 0 ? "succeeded" : "failed", ExitCode = process.ExitCode,
                Stdout = output.ToString(), Stderr = error.ToString(), Truncated = stdout.Result || stderr.Result };
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            // A detached descendant can keep a pipe open after the parent exits.
            var drained = await Task.WhenAny(completion, Task.Delay(2000)) == completion && completion.IsCompletedSuccessfully;
            return result with { Status = token.IsCancellationRequested ? "cancelled" : "timedOut",
                Stdout = drained ? output.ToString() : "", Stderr = drained ? error.ToString() : "",
                Truncated = !drained || stdout.Result || stderr.Result };
        }
    }

    private static async Task<bool> DrainAsync(StreamReader reader, StringBuilder text)
    {
        const int limit = 16384;
        var buffer = new char[4096];
        var truncated = false;
        while (await reader.ReadAsync(buffer.AsMemory()) is > 0 and var count)
        {
            var keep = Math.Min(count, limit - text.Length);
            text.Append(buffer, 0, keep);
            truncated |= keep < count;
        }
        return truncated;
    }
}
