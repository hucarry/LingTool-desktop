using System.Text.RegularExpressions;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed record WorkflowDefinition
{
    public string Id { get; init; } = "";
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public Dictionary<string, string> Variables { get; init; } = [];
    public required WorkflowStep[] Steps { get; init; }
}

internal sealed record WorkflowStep
{
    public required string Id { get; init; }
    public required string ToolId { get; init; }
    public string Name { get; init; } = "";
    public Dictionary<string, string> Args { get; init; } = [];
    public string[] DependsOn { get; init; } = [];
    public int TimeoutSeconds { get; init; } = 300;
    public int Retries { get; init; }
    public bool ContinueOnError { get; init; }
    public bool Enabled { get; init; } = true;
}

internal sealed record PlannedStep(WorkflowStep Step, RunnableTool? Tool);

internal static class WorkflowPlan
{
    private static readonly Regex Reference = new(@"\$\{([^{}]*)\}", RegexOptions.NonBacktracking);

    public static string Expand(string text, Dictionary<string, string> variables,
        IReadOnlyDictionary<string, StepResult> results) => Reference.Replace(text, match =>
    {
        var key = match.Groups[1].Value;
        if (key.StartsWith("vars.", StringComparison.Ordinal)) key = key[5..];
        if (variables.TryGetValue(key, out var value)) return value;
        if (key.StartsWith("steps.", StringComparison.Ordinal)) key = key[6..];
        var parts = key.Split('.');
        if (parts.Length == 2 && results.TryGetValue(parts[0], out var result))
        {
            switch (parts[1])
            {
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

    public static RunnableTool Resolve(IToolRegistry registry, WorkflowStep step)
    {
        var item = string.IsNullOrWhiteSpace(step.ToolId) ? null : registry.GetToolById(step.ToolId);
        if (item == null || !Supported(item))
            throw new ArgumentException($"工具不可用 / Tool unavailable: {step.Id} → {step.ToolId}");
        if ((!item.Type.Equals("command", StringComparison.OrdinalIgnoreCase) &&
             (!Path.IsPathFullyQualified(item.Path) || !File.Exists(item.Path))) ||
            (!string.IsNullOrWhiteSpace(item.Cwd) && !Directory.Exists(item.Cwd)))
            throw new ArgumentException($"工具或工作目录不存在 / Missing tool or working directory: {step.ToolId}");
        return new ToolExecutionSupport(registry).CreateRunnableTool(item);
    }

    public static List<PlannedStep> Build(WorkflowDefinition flow, IToolRegistry registry)
    {
        if (!ValidKey(flow.Id) || string.IsNullOrWhiteSpace(flow.Name) || flow.Name.Length > 128 ||
            flow.Steps is not { Length: > 0 and <= 64 } || flow.Variables is null ||
            flow.Variables.Any(pair => !ValidKey(pair.Key) || pair.Value is null))
            throw new ArgumentException("请检查名称、变量和步骤数量 / Check name, variables and step count (1–64)");

        var ids = new HashSet<string>();
        foreach (var step in flow.Steps)
        {
            if (step is null || !ValidKey(step.Id) || !ids.Add(step.Id) || step.DependsOn is null ||
                step.Args is null || step.Args.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null) ||
                step.TimeoutSeconds is < 1 or > 86400 || step.Retries is < 0 or > 5)
                throw new ArgumentException($"步骤配置无效或 ID 重复 / Invalid or duplicate step: {step?.Id}");
        }
        if (!flow.Steps.Any(s => s.Enabled)) throw new ArgumentException("请启用步骤 / Enable at least one step");
        if (flow.Steps.Any(s => s.DependsOn.Any(id => !ids.Contains(id))))
            throw new ArgumentException("依赖不存在 / Missing dependency");

        var plan = new List<PlannedStep>();
        var previous = new Dictionary<string, StepResult>();
        while (plan.Count < flow.Steps.Length)
        {
            var step = flow.Steps.FirstOrDefault(s => !previous.ContainsKey(s.Id) && s.DependsOn.All(previous.ContainsKey))
                ?? throw new ArgumentException("步骤存在循环依赖 / Dependency cycle");
            RunnableTool? tool = null;
            if (step.Enabled)
            {
                tool = Resolve(registry, step);
                if (step.Args.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != step.Args.Count)
                    throw new ArgumentException($"参数名重复 / Duplicate argument: {step.Id}");
                foreach (var value in step.Args.Values) Expand(value, flow.Variables, previous);
            }
            plan.Add(new(step, tool));
            previous.Add(step.Id, new(step.Id, step.ToolId, step.Name));
        }
        return plan;
    }
}
