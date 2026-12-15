using ToolHub.App.Models;
using ToolHub.App.Runtime;
using ToolHub.App.Utils;

namespace ToolHub.App;

internal sealed class ToolExecutionSupport(IToolRegistry registry, PluginEnvironmentService? environments = null)
{
    internal bool TryResolveRunnableTool(
        MessageContext context,
        string toolId,
        out RunnableTool tool)
    {
        tool = null!;

        var view = registry.GetToolById(toolId);
        if (view is null)
        {
            context.SendMessage(new ErrorMessage(ToolErrorMessages.ToolNotFound(toolId)));
            return false;
        }

        if (!view.Valid)
        {
            context.SendMessage(new ErrorMessage(ToolErrorMessages.ToolInvalid(view.Name), view.ValidationMessage));
            return false;
        }

        if (!TryValidateExecutionPaths(view, out var pathError))
        {
            context.SendMessage(new ErrorMessage(ToolErrorMessages.ToolExecutionPathChanged(view.Name), pathError));
            return false;
        }

        tool = CreateRunnableTool(view);
        return true;
    }

    private static bool TryValidateExecutionPaths(ToolItem tool, out string? error)
    {
        error = null;

        if (tool.Type is "python" or "node" or "executable")
        {
            if (!Path.IsPathRooted(tool.Path) || !File.Exists(tool.Path))
            {
                error = $"Executable or script path does not exist: {tool.Path}";
                return false;
            }
        }

        if (!string.Equals(tool.Type, "url", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(tool.Cwd) || !Directory.Exists(tool.Cwd)))
        {
            error = $"Working directory does not exist: {tool.Cwd}";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(tool.RuntimePath)
            && Path.IsPathRooted(tool.RuntimePath)
            && !File.Exists(tool.RuntimePath))
        {
            error = $"Runtime path does not exist: {tool.RuntimePath}";
            return false;
        }

        return true;
    }

    internal RunnableTool CreateRunnableTool(ToolItem source)
    {
        return new RunnableTool
        {
            Id = source.Id,
            Name = source.Name,
            Type = source.Type,
            Path = source.Path,
            RuntimePath = source.RuntimePath,
            Cwd = source.Cwd,
            ArgsTemplate = source.ArgsTemplate,
            ArgsSpec = ArgsSpecCompiler.Normalize(source.ArgsSpec)
        };
    }

    internal bool TryBuildResolvedRunCommand(
        MessageContext context,
        RunnableTool tool,
        IReadOnlyDictionary<string, string?> args,
        string? rawRuntimePath,
        out ResolvedRunCommand resolvedCommand)
    {
        resolvedCommand = null!;
        string? isolated;
        try
        {
            isolated = tool.Type.Equals("python", StringComparison.OrdinalIgnoreCase)
                ? environments?.ResolveForRun(tool.Id) : null;
        }
        catch (InvalidOperationException ex)
        {
            context.SendMessage(new ErrorMessage(ex.Message));
            return false;
        }
        var runtimeOverride = isolated ?? Program.ResolveRuntimeOverride(rawRuntimePath, tool.Cwd);

        try
        {
            resolvedCommand = RunCommandBuilder.Build(tool, args, runtimeOverride, requireRuntime: isolated != null);
            return true;
        }
        catch (InvalidOperationException ex) when (string.Equals(ex.Message, RuntimeErrorMessages.NoUsablePythonInterpreter, StringComparison.Ordinal))
        {
            context.SendMessage(new ErrorMessage(
                ex.Message,
                "Install Python in the sandbox or choose a valid python.exe in the tool settings."
            ));
            return false;
        }
        catch (InvalidOperationException ex) when (string.Equals(ex.Message, RuntimeErrorMessages.NoUsableNodeRuntime, StringComparison.Ordinal))
        {
            context.SendMessage(new ErrorMessage(
                ex.Message,
                "Install Node.js or choose a valid node.exe in the tool settings."
            ));
            return false;
        }
        catch (NotSupportedException ex)
        {
            context.SendMessage(new ErrorMessage(ex.Message));
            return false;
        }
    }
}
