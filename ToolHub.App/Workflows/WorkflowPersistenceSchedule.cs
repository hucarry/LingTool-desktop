namespace ToolHub.App;

public sealed partial class WorkflowService
{
    private readonly Dictionary<string, (int Minutes, DateTimeOffset Next)> due = [];
    private Timer? timer;

    private void RefreshSchedules()
    {
        var now = DateTimeOffset.UtcNow;
        var enabled = definitions.Where(d => d.IntervalMinutes > 0).ToDictionary(d => d.Id);
        foreach (var id in due.Keys.Where(id => !enabled.ContainsKey(id)).ToArray()) due.Remove(id);
        foreach (var flow in enabled.Values)
            if (!due.TryGetValue(flow.Id, out var entry) || entry.Minutes != flow.IntervalMinutes)
                due[flow.Id] = (flow.IntervalMinutes, now.AddMinutes(flow.IntervalMinutes));
        if (due.Count == 0)
        {
            timer?.Dispose();
            timer = null;
        }
        else timer ??= new Timer(_ => RunScheduled(DateTimeOffset.UtcNow), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    internal void RunScheduled(DateTimeOffset now)
    {
        lock (gate)
        {
            if (disposed || paused) return;
            foreach (var flow in definitions)
            {
                if (!due.TryGetValue(flow.Id, out var entry) || entry.Next > now) continue;
                due[flow.Id] = (entry.Minutes, now.AddMinutes(entry.Minutes));
                if (IsRunning(flow.Id)) continue;
                try { Enqueue([flow], CancellationToken.None); }
                catch (Exception ex)
                {
                    Serilog.Log.Warning(ex, "Scheduled workflow {WorkflowId} could not be queued", flow.Id);
                }
            }
        }
    }
}
