using System.Diagnostics;
using System.Text;
using ToolHub.App.Runtime;

namespace ToolHub.App;

internal sealed record StepResult(string Id, string ToolId, string Name)
{
    public string Status { get; init; } = "pending";
    public string? PluginVersion { get; init; }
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
        Dictionary<string, string> variables, Func<WorkflowRun, Task> checkpoint, CancellationToken token,
        int maxParallel = 1)
    {
        if (maxParallel is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(maxParallel));
        var saved = run.Steps.ToDictionary(s => s.Id);
        var steps = plan.Select(p =>
        {
            if (saved.TryGetValue(p.Step.Id, out var prior) && prior.Status == "succeeded" &&
                prior.ToolId == p.Step.ToolId && prior.PluginVersion == p.PluginVersion) return prior;
            return new StepResult(p.Step.Id, p.Step.ToolId, p.Step.Name) { PluginVersion = p.PluginVersion };
        }).ToArray();
        run = run with { Status = "running", FinishedAt = null, Error = null, Variables = variables };
        var results = steps.Where(s => s.Status == "succeeded").ToDictionary(s => s.Id);
        var pending = Enumerable.Range(0, plan.Count).Where(i => !results.ContainsKey(steps[i].Id)).ToList();
        var active = new Dictionary<int, Task<StepResult>>();
        var failed = false;
        var stop = false;
        string? error = null;

        // Only the scheduler publishes snapshots or changes dependency state. Workers
        // consume arguments synchronously before the process starts and return a value.
        async Task PublishAsync()
        {
            if (token.IsCancellationRequested || error != null) return;
            try { await checkpoint(run with { Steps = steps.ToArray() }); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                error = "Checkpoint failed: " + ex.Message;
                failed = stop = true;
            }
        }

        while (results.Count < plan.Count)
        {
            var i = pending.FirstOrDefault(index => plan[index].Step.DependsOn.All(results.ContainsKey), -1);
            if (i < 0 || active.Count >= maxParallel || active.Values.Any(t => t.IsCompleted) ||
                (active.Count > 0 && (stop || token.IsCancellationRequested)))
            {
                if (active.Count == 0) throw new InvalidOperationException("Unresolved workflow dependencies");
                var finished = await Task.WhenAny(active.Values);
                var index = active.First(pair => pair.Value == finished).Key;
                active.Remove(index);
                var result = steps[index] = await finished;
                var step = plan[index].Step;
                if (result.Status != "succeeded" && result.Attempts <= step.Retries && !stop && !token.IsCancellationRequested)
                {
                    await PublishAsync();
                    pending.Insert(0, index);
                    continue;
                }
                if (result.Status != "succeeded")
                {
                    failed = true;
                    stop |= !step.ContinueOnError;
                }
                results.Add(step.Id, result);
                await PublishAsync();
                continue;
            }

            var planned = plan[i];
            var current = steps[i];
            if (stop || token.IsCancellationRequested || planned.Tool == null ||
                !WorkflowPlan.ShouldRun(planned.Step.When, variables, results))
            {
                // A stopped retry retains the last real failure and its diagnostics.
                if (current.Attempts == 0) steps[i] = current with { Status = "skipped" };
                pending.Remove(i);
                results.Add(current.Id, steps[i]);
                await PublishAsync();
                continue;
            }
            steps[i] = new StepResult(current.Id, current.ToolId, current.Name)
            {
                Status = "running", Attempts = current.Attempts + 1,
                PluginVersion = planned.PluginVersion, DurationMs = current.DurationMs
            };
            await PublishAsync();
            if (stop || token.IsCancellationRequested)
            {
                steps[i] = current;
                continue;
            }
            pending.Remove(i);
            active.Add(i, AttemptAsync(planned, steps[i], variables, results, token));
        }
        return run with { Steps = steps, FinishedAt = DateTimeOffset.UtcNow, Error = error,
            Status = token.IsCancellationRequested ? "cancelled" : failed ? "failed" : "succeeded" };
    }

    private async Task<StepResult> AttemptAsync(PlannedStep planned, StepResult result,
        Dictionary<string, string> variables, IReadOnlyDictionary<string, StepResult> results, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        var (step, tool, version) = planned;
        try
        {
            token.ThrowIfCancellationRequested();
            var resolved = WorkflowPlan.Resolve(registry, step);
            var registered = resolved.Tool!;
            if (resolved.PluginVersion != version)
                throw new InvalidOperationException($"Plugin version changed: {step.ToolId} ({version} → {resolved.PluginVersion})");
            if (tool == null || registered.Path != tool.Path || registered.Type != tool.Type || registered.Cwd != tool.Cwd ||
                registered.RuntimePath != tool.RuntimePath || registered.ArgsTemplate != tool.ArgsTemplate ||
                System.Text.Json.JsonSerializer.Serialize(registered.ArgsSpec) != System.Text.Json.JsonSerializer.Serialize(tool.ArgsSpec))
                throw new InvalidOperationException($"工具配置已更改，请重新运行 / Tool changed, submit again: {step.ToolId}");
            var args = step.Args.ToDictionary(p => p.Key,
                p => (string?)WorkflowPlan.Expand(p.Value, variables, results), StringComparer.OrdinalIgnoreCase);
            var runtime = tool.Type.Equals("python", StringComparison.OrdinalIgnoreCase) ? resolvePython(tool.Id) : null;
            var command = RunCommandBuilder.Build(tool, args, runtime, requireRuntime: runtime != null);
            result = await LaunchAsync(result, command, step.TimeoutSeconds, token);
        }
        catch (Exception ex)
        {
            result = result with { Status = token.IsCancellationRequested ? "cancelled" : "failed", Error = ex.Message };
        }
        return result with { DurationMs = result.DurationMs + watch.ElapsedMilliseconds };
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
