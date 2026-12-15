using System.Text;
using ToolHub.App.Models;
using ToolHub.App.Runtime;
using ToolHub.App.Utils;

namespace ToolHub.App;

internal static class TerminalCommandFactory
{
    internal static string BuildRunCommand(
        string shell,
        RunnableTool tool,
        IReadOnlyDictionary<string, string?> args,
        string? runtimePath)
    {
        return BuildRunCommand(shell, RunCommandBuilder.Build(tool, args, runtimePath));
    }

    internal static string BuildRunCommand(string shell, ResolvedRunCommand command)
    {
        var shellKind = TerminalShellUtilities.GetShellKind(shell);
        var sessionSetup = string.IsNullOrWhiteSpace(command.RuntimePath)
            ? null
            : TerminalSessionSetupBuilder.BuildSessionSetupCommand(shellKind, command.ToolType, command.RuntimePath);

        return shellKind switch
        {
            ShellKind.PowerShell => BuildPowerShellCommand(command.WorkingDirectoryOverride, sessionSetup, command),
            ShellKind.Cmd => BuildCmdCommand(command.WorkingDirectoryOverride, sessionSetup, command),
            _ => BuildGenericCommand(command.WorkingDirectoryOverride, sessionSetup, command)
        };
    }

    internal static string? BuildTerminalBootstrapCommand(
        string shell,
        string? cwd,
        string? toolType,
        string? runtimePath)
    {
        var shellKind = TerminalShellUtilities.GetShellKind(shell);
        var sessionSetup = string.IsNullOrWhiteSpace(toolType) || string.IsNullOrWhiteSpace(runtimePath)
            ? null
            : TerminalSessionSetupBuilder.BuildSessionSetupCommand(shellKind, toolType, runtimePath);

        if (string.IsNullOrWhiteSpace(cwd) && string.IsNullOrWhiteSpace(sessionSetup))
        {
            return null;
        }

        return shellKind switch
        {
            ShellKind.PowerShell => BuildPowerShellBootstrapCommand(cwd, sessionSetup),
            ShellKind.Cmd => BuildCmdBootstrapCommand(cwd, sessionSetup),
            _ => BuildGenericBootstrapCommand(cwd, sessionSetup)
        };
    }

    private static string BuildPowerShellCommand(
        string? cwd,
        string? sessionSetup,
        ResolvedRunCommand command)
    {
        var lines = new List<string>();

        if (!string.IsNullOrWhiteSpace(cwd))
        {
            lines.Add($"Set-Location -LiteralPath {ShellEscaper.QuoteForPowerShell(cwd!)} -ErrorAction Stop");
        }

        if (!string.IsNullOrWhiteSpace(sessionSetup))
        {
            lines.Add(sessionSetup);
        }

        lines.Add($"& {ShellEscaper.QuoteForPowerShell(command.CommandPath)} {string.Join(" ", command.Arguments.Select(ShellEscaper.QuoteForPowerShell))}".TrimEnd());
        return TerminalScriptHelper.BuildPowerShellScriptInvocation(lines);
    }

    private static string BuildCmdCommand(
        string? cwd,
        string? sessionSetup,
        ResolvedRunCommand command)
    {
        var lines = new List<string> { "@echo off" };

        if (!string.IsNullOrWhiteSpace(cwd))
        {
            lines.Add($"cd /d {ShellEscaper.QuoteForCmdArgument(cwd!)}");
        }

        if (!string.IsNullOrWhiteSpace(sessionSetup))
        {
            lines.Add(sessionSetup);
        }

        var parts = new List<string> { command.CommandPath };
        parts.AddRange(command.Arguments);
        lines.Add(string.Join(" ", parts.Select(ShellEscaper.QuoteForCmdArgument)));
        return TerminalScriptHelper.BuildCmdScriptInvocation(lines);
    }

    private static string BuildPowerShellBootstrapCommand(string? cwd, string? sessionSetup)
    {
        var lines = new List<string>();

        if (!string.IsNullOrWhiteSpace(cwd))
        {
            lines.Add($"Set-Location -LiteralPath {ShellEscaper.QuoteForPowerShell(cwd!)} -ErrorAction Stop");
        }

        if (!string.IsNullOrWhiteSpace(sessionSetup))
        {
            lines.Add(sessionSetup);
        }

        return TerminalScriptHelper.BuildPowerShellScriptInvocation(lines);
    }

    private static string BuildCmdBootstrapCommand(string? cwd, string? sessionSetup)
    {
        var lines = new List<string> { "@echo off" };

        if (!string.IsNullOrWhiteSpace(cwd))
        {
            lines.Add($"cd /d {ShellEscaper.QuoteForCmdArgument(cwd!)}");
        }

        if (!string.IsNullOrWhiteSpace(sessionSetup))
        {
            lines.Add(sessionSetup);
        }

        return TerminalScriptHelper.BuildCmdScriptInvocation(lines);
    }

    private static string BuildGenericCommand(
        string? cwd,
        string? sessionSetup,
        ResolvedRunCommand command)
    {
        var sb = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(cwd))
        {
            sb.Append("cd ");
            sb.Append(ShellEscaper.QuoteForPosixShell(cwd!));
            sb.Append(" && ");
        }

        if (!string.IsNullOrWhiteSpace(sessionSetup))
        {
            sb.Append(sessionSetup);
            sb.Append(" && ");
        }

        var parts = new List<string> { command.CommandPath };
        parts.AddRange(command.Arguments);
        sb.Append(string.Join(" ", parts.Select(ShellEscaper.QuoteForPosixShell)));
        sb.Append("\r");

        return sb.ToString();
    }

    private static string? BuildGenericBootstrapCommand(string? cwd, string? sessionSetup)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(cwd))
        {
            parts.Add($"cd {ShellEscaper.QuoteForPosixShell(cwd!)}");
        }

        if (!string.IsNullOrWhiteSpace(sessionSetup))
        {
            parts.Add(sessionSetup);
        }

        if (parts.Count == 0)
        {
            return null;
        }

        return string.Join(" && ", parts) + "\r";
    }
}
