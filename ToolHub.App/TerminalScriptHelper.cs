using System.Text;

namespace ToolHub.App;

internal static class TerminalScriptHelper
{
    private static readonly string TerminalScriptDirectory = Path.Combine(
        Path.GetTempPath(),
        "th"
    );

    internal static string BuildPowerShellScriptInvocation(IReadOnlyList<string> lines)
    {
        var allLines = BuildPowerShellInvocationPrelude()
            .Concat(lines)
            .Concat(["Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue"])
            .ToArray();

        var scriptPath = CreateTerminalScriptFile(".ps1", allLines);
        return $". \"$env:TEMP\\th\\{Path.GetFileName(scriptPath)}\"\r";
    }

    internal static string BuildCmdScriptInvocation(IReadOnlyList<string> lines)
    {
        var allLines = BuildCmdInvocationPrelude()
            .Concat(lines)
            .Concat(["del \"%~f0\" >nul 2>nul"])
            .ToArray();

        var scriptPath = CreateTerminalScriptFile(".cmd", allLines);
        return $"call \"%TEMP%\\th\\{Path.GetFileName(scriptPath)}\"\r";
    }

    private static string CreateTerminalScriptFile(string extension, IReadOnlyList<string> lines)
    {
        Directory.CreateDirectory(TerminalScriptDirectory);
        CleanupOldTerminalScripts();

        var scriptPath = Path.Combine(
            TerminalScriptDirectory,
            $"th-{Guid.NewGuid():N}".Substring(0, 11) + extension
        );

        File.WriteAllLines(scriptPath, lines, ResolveTerminalScriptEncoding(extension));
        return scriptPath;
    }

    private static IEnumerable<string> BuildPowerShellInvocationPrelude() => [];

    private static IEnumerable<string> BuildCmdInvocationPrelude() => ["@setlocal DisableDelayedExpansion"];

    private static Encoding ResolveTerminalScriptEncoding(string extension)
    {
        return extension.ToLowerInvariant() switch
        {
            ".ps1" => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            ".cmd" or ".bat" => Encoding.Default,
            _ => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };
    }

    private static void CleanupOldTerminalScripts()
    {
        try
        {
            if (!Directory.Exists(TerminalScriptDirectory))
            {
                return;
            }

            var threshold = DateTime.UtcNow.AddHours(-12);
            foreach (var file in Directory.EnumerateFiles(TerminalScriptDirectory, "th-*.*"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < threshold)
                    {
                        File.Delete(file);
                    }
                }
                catch
                {
                }
            }

            var legacyDirectory = Path.Combine(Path.GetTempPath(), "ToolHub", "terminal-scripts");
            if (Directory.Exists(legacyDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(legacyDirectory, "toolhub-*.*"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) < threshold)
                        {
                            File.Delete(file);
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }
    }
}
