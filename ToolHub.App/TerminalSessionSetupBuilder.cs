using ToolHub.App.Utils;

namespace ToolHub.App;

internal static class TerminalSessionSetupBuilder
{
    internal static string? BuildSessionSetupCommand(ShellKind shellKind, string toolType, string runtimePath)
    {
        if (string.IsNullOrWhiteSpace(runtimePath) || !Path.IsPathRooted(runtimePath))
        {
            return null;
        }

        var normalizedRuntime = Path.GetFullPath(runtimePath);
        return shellKind switch
        {
            ShellKind.PowerShell => BuildPowerShellSessionSetup(toolType, normalizedRuntime),
            ShellKind.Cmd => BuildCmdSessionSetup(toolType, normalizedRuntime),
            _ => null
        };
    }

    private static string? BuildPowerShellSessionSetup(string toolType, string runtimePath)
    {
        var commands = new List<string>
        {
            "$env:VIRTUAL_ENV_DISABLE_PROMPT = '1'",
            "$env:CONDA_CHANGEPS1 = 'false'",
            "if (-not (Test-Path Function:_ToolHub_Old_Prompt)) { Rename-Item Function:prompt _ToolHub_Old_Prompt -ErrorAction SilentlyContinue }",
            $"function global:prompt {{ Write-Host -NoNewline -ForegroundColor Green {ShellEscaper.QuoteForPowerShell($"({runtimePath}) ")}; if (Test-Path Function:_ToolHub_Old_Prompt) {{ & Function:_ToolHub_Old_Prompt }} else {{ \"PS $($executionContext.SessionState.Path.CurrentLocation)$('>' * ($nestedPromptLevel + 1)) \" }} }}"
        };

        if (string.Equals(toolType, "python", StringComparison.OrdinalIgnoreCase))
        {
            commands.Add(BuildPowerShellPythonResetCommand());

            if (TryGetCondaEnvironmentRoot(runtimePath, out var condaRoot))
            {
                commands.Add($"conda activate {ShellEscaper.QuoteForPowerShell(condaRoot)} | Out-Null");
                return string.Join("; ", commands);
            }

            if (TryGetVirtualEnvActivateScript(runtimePath, out var activateScript))
            {
                commands.Add($". {ShellEscaper.QuoteForPowerShell(activateScript)}");
                return string.Join("; ", commands);
            }

            if (TryGetRuntimeDirectory(runtimePath, out var runtimeDirectory))
            {
                commands.Add(BuildPowerShellPathPrependCommand(runtimeDirectory));
                commands.AddRange(BuildPowerShellBundledPythonEnvironmentCommands(runtimePath));
                commands.Add($"function global:python {{ & {ShellEscaper.QuoteForPowerShell(runtimePath)} @args }}");
                commands.Add($"function global:pip {{ & {ShellEscaper.QuoteForPowerShell(runtimePath)} -m pip @args }}");
                return string.Join("; ", commands);
            }

            return commands.Count > 4 ? string.Join("; ", commands) : null;
        }

        if (string.Equals(toolType, "node", StringComparison.OrdinalIgnoreCase)
            && TryGetRuntimeDirectory(runtimePath, out var nodeRuntimeDirectory))
        {
            commands.Add(BuildPowerShellRuntimeFunctionResetCommand());
            commands.Add(BuildPowerShellPathPrependCommand(nodeRuntimeDirectory));
            commands.Add($"function global:node {{ & {ShellEscaper.QuoteForPowerShell(runtimePath)} @args }}");
            return string.Join("; ", commands);
        }

        return null;
    }

    private static string? BuildCmdSessionSetup(string toolType, string runtimePath)
    {
        var commands = new List<string>
        {
            "set \"VIRTUAL_ENV_DISABLE_PROMPT=1\"",
            "set \"CONDA_CHANGEPS1=false\"",
            $"set \"PROMPT=({ShellEscaper.EscapeForCmdEnvironmentValue(runtimePath)}) $P$G\""
        };

        if (string.Equals(toolType, "python", StringComparison.OrdinalIgnoreCase))
        {
            if (TryGetVirtualEnvActivateBatch(runtimePath, out var activateBatch))
            {
                commands.Add($"call {ShellEscaper.QuoteForCmdArgument(activateBatch)}");
                return string.Join(" && ", commands);
            }

            if (TryGetCondaEnvironmentRoot(runtimePath, out var condaRoot))
            {
                commands.Add($"call conda activate {ShellEscaper.QuoteForCmdArgument(condaRoot)}");
                return string.Join(" && ", commands);
            }

            if (TryGetRuntimeDirectory(runtimePath, out var runtimeDirectory))
            {
                commands.Add($"set \"PATH={ShellEscaper.EscapeForCmdEnvironmentValue(runtimeDirectory)};%PATH%\"");
                commands.AddRange(BuildCmdBundledPythonEnvironmentCommands(runtimePath));
                return string.Join(" && ", commands);
            }

            return commands.Count > 3 ? string.Join(" && ", commands) : null;
        }

        if (string.Equals(toolType, "node", StringComparison.OrdinalIgnoreCase)
            && TryGetRuntimeDirectory(runtimePath, out var nodeRuntimeDirectory))
        {
            commands.Add($"set \"PATH={ShellEscaper.EscapeForCmdEnvironmentValue(nodeRuntimeDirectory)};%PATH%\"");
            return string.Join(" && ", commands);
        }

        return null;
    }

    private static string BuildPowerShellPythonResetCommand()
    {
        return string.Join("; ",
        [
            BuildPowerShellRuntimeFunctionResetCommand(),
            "Remove-Item Env:PYTHONHOME -ErrorAction SilentlyContinue",
            "Remove-Item Env:TCL_LIBRARY -ErrorAction SilentlyContinue",
            "Remove-Item Env:TK_LIBRARY -ErrorAction SilentlyContinue",
            "if (Get-Command conda -ErrorAction SilentlyContinue) { while ($env:CONDA_SHLVL -and [int]$env:CONDA_SHLVL -gt 0) { conda deactivate | Out-Null } } elseif (Get-Command deactivate -ErrorAction SilentlyContinue) { try { deactivate | Out-Null } catch {} }"
        ]);
    }

    private static string BuildPowerShellRuntimeFunctionResetCommand()
    {
        return "foreach ($toolHubName in 'python', 'pip', 'node') { if (Test-Path (\"Function:\" + $toolHubName)) { Remove-Item (\"Function:\" + $toolHubName) -ErrorAction SilentlyContinue }; if (Test-Path (\"Alias:\" + $toolHubName)) { Remove-Item (\"Alias:\" + $toolHubName) -ErrorAction SilentlyContinue } }";
    }

    private static string BuildPowerShellPathPrependCommand(string runtimeDirectory)
    {
        var literal = ShellEscaper.QuoteForPowerShell(runtimeDirectory);
        return $"$env:PATH = {literal} + ';' + ((($env:PATH -split ';') | Where-Object {{ $_ -and $_ -ne {literal} }}) -join ';')";
    }

    private static IEnumerable<string> BuildPowerShellBundledPythonEnvironmentCommands(string runtimePath)
    {
        if (!TryGetPythonRuntimeRoot(runtimePath, out var pythonRoot))
        {
            return [];
        }

        var commands = new List<string> { $"$env:PYTHONHOME = {ShellEscaper.QuoteForPowerShell(pythonRoot)}" };

        if (TryGetTclLibraryPath(pythonRoot, out var tclLibrary))
        {
            commands.Add($"$env:TCL_LIBRARY = {ShellEscaper.QuoteForPowerShell(tclLibrary)}");
        }

        if (TryGetTkLibraryPath(pythonRoot, out var tkLibrary))
        {
            commands.Add($"$env:TK_LIBRARY = {ShellEscaper.QuoteForPowerShell(tkLibrary)}");
        }

        return commands;
    }

    private static IEnumerable<string> BuildCmdBundledPythonEnvironmentCommands(string runtimePath)
    {
        if (!TryGetPythonRuntimeRoot(runtimePath, out var pythonRoot))
        {
            return [];
        }

        var commands = new List<string> { $"set \"PYTHONHOME={ShellEscaper.EscapeForCmdEnvironmentValue(pythonRoot)}\"" };

        if (TryGetTclLibraryPath(pythonRoot, out var tclLibrary))
        {
            commands.Add($"set \"TCL_LIBRARY={ShellEscaper.EscapeForCmdEnvironmentValue(tclLibrary)}\"");
        }

        if (TryGetTkLibraryPath(pythonRoot, out var tkLibrary))
        {
            commands.Add($"set \"TK_LIBRARY={ShellEscaper.EscapeForCmdEnvironmentValue(tkLibrary)}\"");
        }

        return commands;
    }

    private static bool TryGetPythonRuntimeRoot(string runtimePath, out string pythonRoot)
    {
        pythonRoot = string.Empty;
        try
        {
            var runtimeDirectory = Path.GetDirectoryName(runtimePath);
            if (string.IsNullOrWhiteSpace(runtimeDirectory))
            {
                return false;
            }

            pythonRoot = Path.GetFullPath(runtimeDirectory);
            return Directory.Exists(pythonRoot);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetTclLibraryPath(string pythonRoot, out string tclLibraryPath)
    {
        return TryGetFirstExistingDirectory(
            out tclLibraryPath,
            Path.Combine(pythonRoot, "tcl", "tcl8.6"),
            Path.Combine(pythonRoot, "Library", "lib", "tcl8.6"),
            Path.Combine(pythonRoot, "lib", "tcl8.6")
        );
    }

    private static bool TryGetTkLibraryPath(string pythonRoot, out string tkLibraryPath)
    {
        return TryGetFirstExistingDirectory(
            out tkLibraryPath,
            Path.Combine(pythonRoot, "tcl", "tk8.6"),
            Path.Combine(pythonRoot, "Library", "lib", "tk8.6"),
            Path.Combine(pythonRoot, "lib", "tk8.6")
        );
    }

    private static bool TryGetFirstExistingDirectory(out string resolvedPath, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
            {
                resolvedPath = candidate;
                return true;
            }
        }

        resolvedPath = string.Empty;
        return false;
    }

    private static bool TryGetRuntimeDirectory(string runtimePath, out string runtimeDirectory)
    {
        runtimeDirectory = Path.GetDirectoryName(runtimePath) ?? string.Empty;
        return !string.IsNullOrWhiteSpace(runtimeDirectory);
    }

    private static bool TryGetVirtualEnvActivateScript(string runtimePath, out string activateScriptPath)
    {
        activateScriptPath = string.Empty;
        var runtimeDirectory = Path.GetDirectoryName(runtimePath);
        if (string.IsNullOrWhiteSpace(runtimeDirectory))
        {
            return false;
        }

        if (!string.Equals(Path.GetFileName(runtimeDirectory), "Scripts", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var environmentRoot = Directory.GetParent(runtimeDirectory)?.FullName;
        if (string.IsNullOrWhiteSpace(environmentRoot)
            || !File.Exists(Path.Combine(environmentRoot, "pyvenv.cfg")))
        {
            return false;
        }

        var candidate = Path.Combine(runtimeDirectory, "Activate.ps1");
        if (!File.Exists(candidate))
        {
            return false;
        }

        activateScriptPath = candidate;
        return true;
    }

    private static bool TryGetVirtualEnvActivateBatch(string runtimePath, out string activateBatchPath)
    {
        activateBatchPath = string.Empty;
        var runtimeDirectory = Path.GetDirectoryName(runtimePath);
        if (string.IsNullOrWhiteSpace(runtimeDirectory))
        {
            return false;
        }

        if (!string.Equals(Path.GetFileName(runtimeDirectory), "Scripts", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var environmentRoot = Directory.GetParent(runtimeDirectory)?.FullName;
        if (string.IsNullOrWhiteSpace(environmentRoot)
            || !File.Exists(Path.Combine(environmentRoot, "pyvenv.cfg")))
        {
            return false;
        }

        var candidate = Path.Combine(runtimeDirectory, "activate.bat");
        if (!File.Exists(candidate))
        {
            return false;
        }

        activateBatchPath = candidate;
        return true;
    }

    private static bool TryGetCondaEnvironmentRoot(string runtimePath, out string environmentRoot)
    {
        environmentRoot = string.Empty;
        var runtimeDirectory = Path.GetDirectoryName(runtimePath);
        if (string.IsNullOrWhiteSpace(runtimeDirectory))
        {
            return false;
        }

        var candidate = Path.GetFullPath(runtimeDirectory);
        if (Directory.Exists(Path.Combine(candidate, "conda-meta")))
        {
            environmentRoot = candidate;
            return true;
        }

        return false;
    }
}
