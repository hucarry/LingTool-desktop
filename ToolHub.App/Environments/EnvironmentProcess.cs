using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ToolHub.App;

internal static class EnvironmentProcess
{
    public static IEnumerable<string> Interpreters()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "python.exe", "python3.exe" } : ["python3", "python"];
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var folder = dir.Trim('"');
            if (!Path.IsPathFullyQualified(folder) || folder.EndsWith("WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var name in names)
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path)) yield return path;
            }
        }
    }

    public static async Task<string> Run(string python, string cwd, string[] args, CancellationToken token, Action<string>? log = null)
    {
        var start = new ProcessStartInfo(python)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = cwd,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in new[] { "-I", "-X", "utf8", "-u" }.Concat(args)) start.ArgumentList.Add(arg);
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("PIP_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        start.Environment.Remove("VIRTUAL_ENV");
        start.Environment["PIP_CONFIG_FILE"] = OperatingSystem.IsWindows() ? "nul" : "/dev/null";
        start.Environment["PIP_DISABLE_PIP_VERSION_CHECK"] = "1";
        start.Environment["PIP_NO_INPUT"] = "1";
        start.Environment["PIP_REQUIRE_VIRTUALENV"] = "1";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        timeout.Token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("启动失败 / Cannot start Python");
        async Task<string> Drain(StreamReader reader)
        {
            var text = new StringBuilder();
            while (await reader.ReadLineAsync(timeout.Token) is { } line)
            {
                line = Regex.Replace(line, @"(https?://)[^/\s]*@", "$1***@");
                log?.Invoke(line);
                if (text.Length < 2_000_000) text.AppendLine(line);
            }
            return text.ToString().Trim();
        }
        using var registration = timeout.Token.Register(() => {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var stdout = Drain(process.StandardOutput);
        var stderr = Drain(process.StandardError);
        try
        {
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync());
            timeout.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("操作超时 / Operation timed out");
        }
        if (process.ExitCode != 0)
        {
            var message = await stderr;
            if (message.Length == 0) message = await stdout;
            throw new InvalidOperationException($"Python ({process.ExitCode}): {message[..Math.Min(message.Length, 1500)]}");
        }
        return await stdout;
    }
}
