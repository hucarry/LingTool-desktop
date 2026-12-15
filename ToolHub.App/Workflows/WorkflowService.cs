using System.Text.Json;
using ToolHub.App.Utils;

namespace ToolHub.App;

public sealed partial class WorkflowService : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object gate = new();
    private readonly string directory;
    private readonly IToolRegistry registry;
    private readonly WorkflowRunner runner;
    private List<WorkflowDefinition> definitions;
    private List<WorkflowRun> history;
    private bool disposed;

    public WorkflowService(string root, IToolRegistry registry, Func<string, string?> resolvePython)
    {
        directory = Path.Combine(Path.GetFullPath(root), "workflows");
        this.registry = registry;
        runner = new(registry, resolvePython);
        definitions = Read<WorkflowDefinition>("definitions.json");
        history = Read<WorkflowRun>("history.json");
    }

    private List<T> Read<T>(string file)
    {
        var path = Path.Combine(directory, file);
        if (!File.Exists(path)) return [];
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<List<T>>(stream, Json) ?? throw new InvalidDataException(file);
    }

    private void Write<T>(string file, List<T> data)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, file);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, data, Json);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private static string? Field(JsonElement input, string key) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(key, out var value) ? value.GetString() : null;

    public Task<object> HandleAsync(string action, JsonElement input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var id = Field(input, "workflowId") ?? Field(input, "id");
            var runId = Field(input, "runId") ?? id;
            WorkflowDefinition Get() => definitions.FirstOrDefault(d => d.Id == id)
                ?? throw new KeyNotFoundException("找不到工作流 / Workflow not found");
            WorkflowRun Status() => history.FirstOrDefault(r => r.RunId == runId)
                ?? throw new KeyNotFoundException("找不到运行记录 / Run not found");
            object result;
            switch (action)
            {
                case "list": result = definitions; break;
                case "tools":
                    result = registry.GetTools().Where(WorkflowPlan.Supported)
                        .Select(t => new { t.Id, t.Name, t.Type, fields = ArgsSpecCompiler.ExtractPlaceholders(t.ArgsSpec, t.ArgsTemplate) }).ToArray();
                    break;
                case "get": case "export": result = Get(); break;
                case "save": case "import": case "validate":
                    var payload = input.TryGetProperty("workflow", out var nested) ? nested : input;
                    var flow = payload.Deserialize<WorkflowDefinition>(Json) ?? throw new ArgumentException("工作流为空 / Empty workflow");
                    if (action == "import" || string.IsNullOrWhiteSpace(flow.Id)) flow = flow with { Id = Guid.NewGuid().ToString("N") };
                    var plan = WorkflowPlan.Build(flow, registry);
                    if (action == "validate") result = new { valid = true, order = plan.Select(p => p.Step.Id) };
                    else
                    {
                        Store([flow, .. definitions.Where(d => d.Id != flow.Id)]);
                        result = flow;
                    }
                    break;
                case "delete":
                    var target = Get();
                    if (IsRunning(target.Id)) throw new InvalidOperationException("工作流运行中 / Workflow running");
                    Store(definitions.Where(d => d.Id != target.Id).ToList());
                    result = new { deleted = true };
                    break;
                case "run":
                    var selected = Get();
                    if (IsRunning(selected.Id)) throw new InvalidOperationException("已有任务，请使用批量队列 / Use batch for concurrent submissions");
                    result = Enqueue([Override(selected, input)], token)[0];
                    break;
                case "batch": case "enqueue":
                    var items = input.GetProperty("items");
                    if (items.GetArrayLength() is < 1 or > 100) throw new ArgumentException("批量数量 / Batch size 1–100");
                    result = Enqueue(items.EnumerateArray().Select(item =>
                    {
                        var key = Field(item, "workflowId") ?? id;
                        var definition = definitions.FirstOrDefault(d => d.Id == key)
                            ?? throw new KeyNotFoundException("找不到工作流 / Workflow not found");
                        return Override(definition, item);
                    }).ToArray(), token);
                    break;
                case "retry":
                    var previous = Status();
                    if (previous.Status != "failed") throw new InvalidOperationException("只能重试失败任务 / Only failed jobs can be retried");
                    var retry = definitions.FirstOrDefault(d => d.Id == previous.WorkflowId)
                        ?? throw new KeyNotFoundException("找不到工作流 / Workflow not found");
                    var merged = new Dictionary<string,string>(retry.Variables);
                    foreach (var pair in previous.Variables) merged[pair.Key] = pair.Value;
                    result = Enqueue([retry with { Variables = merged }], token)[0];
                    break;
                case "queue": result = QueueState(); break;
                case "pause": case "resume": case "cancel":
                    Control(action, runId);
                    result = QueueState();
                    break;
                case "history":
                    result = history.Where(r => id is null || r.WorkflowId == id).Select(Summary).ToArray();
                    break;
                case "status": case "getRun": result = Status(); break;
                case "clearHistory":
                    var keep = history.Where(r => r.FinishedAt is null || id != null && r.WorkflowId != id).ToList();
                    Write("history.json", keep.Where(r => r.FinishedAt is not null).ToList());
                    history = keep;
                    result = new { cleared = true };
                    break;
                default: throw new ArgumentException($"未知工作流操作 / Unknown workflow action: {action}");
            }
            return Task.FromResult<object>(JsonSerializer.SerializeToElement(result, Json));
        }
    }

    private void Store(List<WorkflowDefinition> next)
    {
        Write("definitions.json", next);
        definitions = next;
    }
}
