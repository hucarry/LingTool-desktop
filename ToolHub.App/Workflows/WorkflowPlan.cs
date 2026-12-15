using System.Text.RegularExpressions;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed record WorkflowDefinition
{
    public string Id { get; init; } = "";
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public Dictionary<string, string> Variables { get; init; } = [];
    public int MaxParallel { get; init; } = 1;
    public int IntervalMinutes { get; init; }
    public required WorkflowStep[] Steps { get; init; }
}

internal sealed record WorkflowStep
{
    public required string Id { get; init; }
    public required string ToolId { get; init; }
    public string Name { get; init; } = "";
    public Dictionary<string, string> Args { get; init; } = [];
    public string When { get; init; } = "";
    public string[] DependsOn { get; init; } = [];
    public int TimeoutSeconds { get; init; } = 300;
    public int Retries { get; init; }
    public bool ContinueOnError { get; init; }
    public bool Enabled { get; init; } = true;
}

internal sealed record PlannedStep(WorkflowStep Step, RunnableTool? Tool, string? PluginVersion = null);

internal static class WorkflowPlan
{
    private static readonly Regex Reference = new(@"\$\{([^{}]*)\}", RegexOptions.NonBacktracking);

    // Parse before expansion so tool output cannot introduce operators.
    private static readonly Regex Comparison = new(
        """^(\$\{[^{}]+\})\s*(==|!=)\s*(?:"([^"]*)"|'([^']*)'|([\w.\-]+))$""",
        RegexOptions.NonBacktracking);

    public static bool ShouldRun(string when, Dictionary<string, string> variables,
        IReadOnlyDictionary<string, StepResult> results, ISet<string>? dependencies = null)
    {
        var expression = when.Trim();
        if (expression is "" or "true") return true;
        if (expression == "false") return false;
        var match = Comparison.Match(expression);
        if (!match.Success) throw new ArgumentException($"Invalid when: {when}");
        var left = Expand(match.Groups[1].Value, variables, results, dependencies);
        var right = match.Groups[3].Value + match.Groups[4].Value + match.Groups[5].Value;
        return (left == right) == (match.Groups[2].Value == "==");
    }

    public static string Expand(string text, Dictionary<string, string> variables,
        IReadOnlyDictionary<string, StepResult> results, ISet<string>? dependencies = null) => Reference.Replace(text, match =>
    {
        var key = match.Groups[1].Value;
        if (key.StartsWith("vars.", StringComparison.Ordinal)) key = key[5..];
        if (variables.TryGetValue(key, out var value)) return value;
        if (key.StartsWith("steps.", StringComparison.Ordinal)) key = key[6..];
        var parts = key.Split('.');
        if (parts.Length == 2 && results.TryGetValue(parts[0], out var result))
        {
            dependencies?.Add(parts[0]);
            switch (parts[1])
            {
                case "status": return result.Status;
                case "stdout": return result.Stdout.TrimEnd('\r', '\n');
                case "stderr": return result.Stderr.TrimEnd('\r', '\n');
                case "exitCode": return result.ExitCode?.ToString() ?? "";
            }
        }
        throw new ArgumentException($"未知变量或步骤尚未执行 / Unknown or forward reference: {match.Value}");
    });

    private static bool ValidKey(string key) => !string.IsNullOrEmpty(key) && key.Length <= 80 &&
        key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    public static bool Supported(ToolItem? item) => item is { Valid: true } &&
        item.Type.ToLowerInvariant() is "command" or "python" or "executable" or "node";

    public static PlannedStep Resolve(IToolRegistry registry, WorkflowStep step)
    {
        var item = string.IsNullOrWhiteSpace(step.ToolId) ? null : registry.GetToolById(step.ToolId);
        if (item == null || !Supported(item))
            throw new ArgumentException($"工具不可用 / Tool unavailable: {step.Id} → {step.ToolId}");
        if ((!item.Type.Equals("command", StringComparison.OrdinalIgnoreCase) &&
             (!Path.IsPathFullyQualified(item.Path) || !File.Exists(item.Path))) ||
            (!string.IsNullOrWhiteSpace(item.Cwd) && !Directory.Exists(item.Cwd)))
            throw new ArgumentException($"工具或工作目录不存在 / Missing tool or working directory: {step.ToolId}");
        string? version = null;
        if (item.Tags.Contains("toolhub:plugin"))
        {
            if (string.IsNullOrWhiteSpace(item.Cwd)) throw new InvalidDataException("Missing plugin directory");
            var manifest = PluginPackage.Read(item.Cwd, ManifestJson);
            if (manifest.Id != item.Id || manifest.Runtime.Type != item.Type ||
                !string.Equals(Path.GetFullPath(manifest.Runtime.Entry, item.Cwd), item.Path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Plugin mismatch: {step.ToolId}");
            HubCompatibility.Require(manifest);
            version = manifest.Version;
        }
        return new(step, new ToolExecutionSupport(registry).CreateRunnableTool(item), version);
    }

    private static readonly System.Text.Json.JsonSerializerOptions ManifestJson = new() { PropertyNameCaseInsensitive = true };

    public static List<PlannedStep> Build(WorkflowDefinition flow, IToolRegistry registry)
    {
        if (flow.MaxParallel is < 1 or > 64 || flow.IntervalMinutes < 0)
            throw new ArgumentException("Invalid maxParallel (1–64) or intervalMinutes (>= 0)");
        if (!ValidKey(flow.Id) || string.IsNullOrWhiteSpace(flow.Name) || flow.Name.Length > 128 ||
            flow.Steps is not { Length: > 0 and <= 64 } || flow.Variables is null ||
            flow.Variables.Any(pair => !ValidKey(pair.Key) || pair.Value is null))
            throw new ArgumentException("请检查名称、变量和步骤数量 / Check name, variables and step count (1–64)");

        var ids = new HashSet<string>();
        foreach (var step in flow.Steps)
        {
            if (step is null || !ValidKey(step.Id) || !ids.Add(step.Id) || step.DependsOn is null || step.When is null ||
                step.Args is null || step.Args.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null) ||
                step.TimeoutSeconds is < 1 or > 86400 || step.Retries is < 0 or > 5)
                throw new ArgumentException($"步骤配置无效或 ID 重复 / Invalid or duplicate step: {step?.Id}");
        }
        if (!flow.Steps.Any(s => s.Enabled)) throw new ArgumentException("请启用步骤 / Enable at least one step");
        if (flow.Steps.Any(s => s.DependsOn.Any(id => !ids.Contains(id))))
            throw new ArgumentException("依赖不存在 / Missing dependency");

        // Discover edges using the same parser as runtime expansion.
        var placeholders = flow.Steps.ToDictionary(s => s.Id, s => new StepResult(s.Id, s.ToolId, s.Name));
        var remaining = new List<WorkflowStep>();
        foreach (var step in flow.Steps)
        {
            var dependencies = step.DependsOn.ToHashSet();
            if (step.Enabled)
            {
                if (step.Args.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != step.Args.Count)
                    throw new ArgumentException($"参数名重复 / Duplicate argument: {step.Id}");
                foreach (var value in step.Args.Values) Expand(value, flow.Variables, placeholders, dependencies);
                ShouldRun(step.When, flow.Variables, placeholders, dependencies);
            }
            remaining.Add(step with { DependsOn = dependencies.ToArray() });
        }

        var plan = new List<PlannedStep>();
        var previous = new HashSet<string>();
        while (remaining.Count > 0)
        {
            var step = remaining.FirstOrDefault(s => s.DependsOn.All(previous.Contains))
                ?? throw new ArgumentException("步骤存在循环依赖 / Dependency cycle");
            plan.Add(step.Enabled ? Resolve(registry, step) : new(step, null));
            previous.Add(step.Id);
            remaining.Remove(step);
        }
        return plan;
    }
}
