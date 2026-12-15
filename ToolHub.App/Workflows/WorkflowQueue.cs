namespace ToolHub.App;

public sealed partial class WorkflowService
{
    // Queue state and history snapshots are protected by gate. Never await under the lock.
    private sealed class Job(WorkflowRun run, List<PlannedStep> plan, int maxParallel, CancellationToken token)
    {
        public WorkflowRun Run = run;
        public readonly List<PlannedStep> Plan = plan;
        public readonly CancellationTokenSource Source = CancellationTokenSource.CreateLinkedTokenSource(token);
        public readonly int MaxParallel = maxParallel;
        public bool Paused;
    }

    private readonly List<Job> queue = [];
    private Job? current;
    private bool paused;
    private TaskCompletionSource wake = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool IsRunning(string id) => queue.Any(j => j.Run.WorkflowId == id);
    private static object Summary(WorkflowRun r) => new { r.RunId, r.WorkflowId, r.Name, r.StartedAt, r.FinishedAt, r.Status };
    private object QueueState() => new
    {
        paused,
        items = queue.Select(j => new { j.Run.RunId, j.Run.WorkflowId, j.Run.Name, j.Run.StartedAt,
            j.Run.FinishedAt, j.Run.Status, individuallyPaused = j.Paused }).ToArray()
    };

    private static WorkflowDefinition Override(WorkflowDefinition flow, System.Text.Json.JsonElement item)
    {
        if (!item.TryGetProperty("variables", out var overrides)) return flow;
        var values = new Dictionary<string, string>(flow.Variables);
        foreach (var pair in overrides.EnumerateObject()) values[pair.Name] = pair.Value.GetString() ?? "";
        return flow with { Variables = values };
    }

    private WorkflowRun[] Enqueue(WorkflowDefinition[] flows, CancellationToken token, WorkflowRun? prior = null)
    {
        if (queue.Count + flows.Length > 100) throw new InvalidOperationException("队列已满 / Queue full (100)");
        // Validate the entire batch before making any job visible.
        var plans = flows.Select(flow => WorkflowPlan.Build(flow, registry)).ToArray();
        if (prior != null) ValidateRecovery(prior, flows[0], plans[0]);
        var jobs = flows.Select((flow, i) => new Job(new WorkflowRun(Guid.NewGuid().ToString("N"), flow.Id, flow.Name,
            plans[i].Select((p, index) => prior?.Steps[index] is { Status: "succeeded" } saved ? saved :
                new StepResult(p.Step.Id, p.Step.ToolId, p.Step.Name) { PluginVersion = p.PluginVersion }).ToArray())
            { Variables = flow.Variables, Status = "queued" }, plans[i], flow.MaxParallel, token)).ToArray();
        try
        {
            for (var i = 0; i < jobs.Length; i++) fingerprints[jobs[i].Run.RunId] = Fingerprint(flows[i]);
            SaveQueue(queue.Concat(jobs));
        }
        catch
        {
            foreach (var job in jobs)
            {
                fingerprints.Remove(job.Run.RunId);
                job.Source.Dispose();
            }
            throw;
        }
        foreach (var job in jobs)
        {
            queue.Add(job);
            history.Insert(0, job.Run);
            job.Source.Token.Register(() => { _ = Task.Run(() => CancelPending(job)); });
        }
        Pump();
        return jobs.Select(j => j.Run).ToArray();
    }

    private void Update(Job job, WorkflowRun next)
    {
        history[history.IndexOf(job.Run)] = next;
        job.Run = next;
    }

    private void Control(string action, string? runId)
    {
        if (runId is null && action != "cancel") paused = action == "pause";
        else
        {
            var jobs = queue.Where(j => runId is null || j.Run.RunId == runId).ToArray();
            foreach (var job in jobs)
            {
                if (action == "cancel")
                {
                    job.Source.Cancel();
                    CancelPending(job);
                }
                else
                {
                    job.Paused = action == "pause";
                    if (job != current)
                        Update(job, job.Run with { Status = job.Paused ? "paused" : "queued" });
                }
            }
        }
        if (action != "cancel" && queue.Count > 0) SaveQueue(queue);
        wake.TrySetResult();
        wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Pump();
    }

    private void CancelPending(Job job)
    {
        lock (gate)
        {
            if (disposed || job == current || !queue.Contains(job)) return;
            Complete(job, job.Run with { Status = "cancelled", FinishedAt = DateTimeOffset.UtcNow,
                Steps = job.Run.Steps.Select(s => s.Status == "succeeded" ? s : s with { Status = "skipped" }).ToArray() });
        }
    }

    private async Task Checkpoint(Job job, WorkflowRun snapshot)
    {
        while (true)
        {
            Task signal;
            lock (gate)
            {
                job.Source.Token.ThrowIfCancellationRequested();
                if (!paused && !job.Paused)
                {
                    Update(job, snapshot with { Status = "running" });
                    SaveQueue(queue);
                    return;
                }
                Update(job, snapshot with { Status = "paused", Steps = snapshot.Steps.Select((s, i) =>
                    s.Status == "running" && job.Run.Steps[i].Status != "running" ? s with { Status = "pending", Attempts = s.Attempts - 1 } : s).ToArray() });
                SaveQueue(queue);
                signal = wake.Task;
            }
            await signal.WaitAsync(job.Source.Token);
        }
    }

    private void Pump()
    {
        if (disposed || paused || current != null) return;
        var job = queue.FirstOrDefault(j => !j.Paused && !j.Source.IsCancellationRequested);
        if (job == null) return;
        current = job;
        Update(job, job.Run with { Status = "running" });
        var run = job.Run;
        _ = Task.Run(async () =>
        {
            WorkflowRun final;
            try { final = await runner.ExecuteAsync(run, job.Plan, run.Variables, snapshot => Checkpoint(job, snapshot), job.Source.Token, job.MaxParallel); }
            catch (Exception ex)
            {
                lock (gate) final = job.Run with { Status = "failed", Error = ex.Message, FinishedAt = DateTimeOffset.UtcNow };
            }
            lock (gate)
            {
                if (disposed)
                {
                    job.Source.Dispose();
                    return;
                }
                current = null;
                Complete(job, final);
                Pump();
            }
        });
    }

    private void Complete(Job job, WorkflowRun final)
    {
        Update(job, final);
        queue.Remove(job);
        job.Source.Dispose();
        try
        {
            // Commit the terminal record first. Reload de-duplicates by run ID after a crash.
            SaveHistory(history);
            SaveQueue(queue);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Update(job, final with { Error = "保存失败 / Persistence failed: " + ex.Message });
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            timer?.Dispose();
            // Leave durable checkpoints intact. Late callbacks must not overwrite a reopened store.
            foreach (var job in queue)
            {
                if (job == current) job.Source.Cancel();
                else job.Source.Dispose();
            }
        }
    }
}
