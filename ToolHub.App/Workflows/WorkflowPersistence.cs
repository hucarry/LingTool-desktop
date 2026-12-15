using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ToolHub.App;

public sealed partial class WorkflowService
{
    private readonly Dictionary<string, string> fingerprints = [];

    private static string Fingerprint(WorkflowDefinition flow) => Convert.ToHexString(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { flow.Steps, flow.Variables }, Json)));

    private void ValidateRecovery(WorkflowRun prior, WorkflowDefinition flow, List<PlannedStep> plan)
    {
        if (plan.Count != prior.Steps.Length || plan.Where((p, i) => p.Step.Id != prior.Steps[i].Id ||
            p.Step.ToolId != prior.Steps[i].ToolId || p.PluginVersion != prior.Steps[i].PluginVersion).Any() ||
            fingerprints.TryGetValue(prior.RunId, out var hash) && hash != Fingerprint(flow))
            throw new InvalidOperationException("步骤或插件版本已更改 / Steps or plugin version changed");
    }

    private static bool ValidDefinitions(List<WorkflowDefinition> flows) =>
        flows.All(f => f != null && !string.IsNullOrWhiteSpace(f.Id) && !string.IsNullOrWhiteSpace(f.Name) &&
            f.Variables != null && f.IntervalMinutes >= 0 && f.MaxParallel is >= 1 and <= 64 &&
            f.Steps is { Length: > 0 and <= 64 } && f.Steps.All(s => s != null && !string.IsNullOrEmpty(s.Id) &&
                s.Args != null && s.DependsOn != null)) && flows.DistinctBy(f => f.Id).Count() == flows.Count;

    private List<T> Read<T>(string file, Func<List<T>, bool> valid)
    {
        var path = Path.Combine(directory, file);
        if (!File.Exists(path)) return [];
        try
        {
            using var stream = File.OpenRead(path);
            var data = JsonSerializer.Deserialize<List<T>>(stream, Json);
            return data != null && valid(data) ? data : throw new InvalidDataException(file);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            File.Move(path, $"{path}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}.bak");
            return [];
        }
    }

    private void Write<T>(string file, T data)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, file);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = File.Create(temp))
            {
                JsonSerializer.Serialize(stream, data, Json);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    // Keep the flat V1.5 history format. The fingerprint is private persistence metadata.
    private JsonObject ToStoredRun(WorkflowRun run)
    {
        var node = JsonSerializer.SerializeToNode(run, Json)!.AsObject();
        if (fingerprints.TryGetValue(run.RunId, out var hash)) node["fingerprint"] = hash;
        return node;
    }

    private List<WorkflowRun> ReadRuns(string file)
    {
        var runs = new List<WorkflowRun>();
        var nodes = Read<JsonElement>(file, items =>
        {
            var ids = new HashSet<string>();
            foreach (var item in items)
            {
                var run = item.Deserialize<WorkflowRun>(Json);
                if (run == null || string.IsNullOrWhiteSpace(run.RunId) || !ids.Add(run.RunId) ||
                    string.IsNullOrWhiteSpace(run.WorkflowId) || run.Variables == null ||
                    run.Steps is not { Length: > 0 and <= 64 } || run.Steps.Any(s => s == null ||
                        string.IsNullOrEmpty(s.Id) || s.Stdout == null || s.Stderr == null) ||
                    item.TryGetProperty("fingerprint", out var hash) && hash.ValueKind != JsonValueKind.String) return false;
                runs.Add(run);
            }
            return true;
        });
        if (nodes.Count == 0) return [];
        for (int i = 0; i < nodes.Count; i++)
            if (Field(nodes[i], "fingerprint") is { } hash) fingerprints.TryAdd(runs[i].RunId, hash);
        return runs;
    }

    private List<WorkflowRun> LoadHistory()
    {
        var completed = ReadRuns("history.json");
        var pending = ReadRuns("queue.json");
        if (pending.Count == 0 && completed.All(r => r.FinishedAt != null)) return completed;
        var now = DateTimeOffset.UtcNow;
        var runs = completed.Concat(pending).DistinctBy(r => r.RunId).Select(r => r.FinishedAt != null ? r : r with
        {
            Status = "interrupted", FinishedAt = now, Error = "上次运行中断，请手动恢复 / Interrupted, recover manually",
            Steps = r.Steps.Select(s => s.Status == "running" ? s with { Status = "interrupted" } : s).ToArray()
        }).OrderByDescending(r => r.FinishedAt).ToList();
        SaveHistory(runs);
        SaveQueue([]);
        return runs;
    }

    private void SaveQueue(IEnumerable<Job> jobs) => Write("queue.json", jobs.Select(j => ToStoredRun(j.Run)));

    private void SaveHistory(List<WorkflowRun> runs)
    {
        // A full 100-job queue can be interrupted at once. Keep it outside the 50 completed slots.
        var finished = runs.Where(r => r.FinishedAt != null).OrderByDescending(r => r.FinishedAt)
            .GroupBy(r => r.Status == "interrupted").SelectMany(g => g.Take(g.Key ? 100 : 50))
            .OrderByDescending(r => r.FinishedAt).ToList();
        Write("history.json", finished.Select(ToStoredRun));
        var retained = finished.Select(r => r.RunId).ToHashSet();
        runs.RemoveAll(r => r.FinishedAt != null && !retained.Contains(r.RunId));
        retained.UnionWith(runs.Select(r => r.RunId));
        foreach (var id in fingerprints.Keys.Where(id => !retained.Contains(id)).ToArray()) fingerprints.Remove(id);
    }
}
