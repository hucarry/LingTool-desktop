using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ToolHub.App;

internal static class StudioDebugger
{
    private const string Prefix = "TOOLHUB_RESULT:";

    internal static async Task<object> RunAsync(string path, PluginManifest manifest, string[] args,
        string output, CancellationToken token)
    {
        if (manifest.Runtime.Type != "python") throw new InvalidDataException("工作室仅支持调试 Python 项目。");
        var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "python" : "python3")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = path,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            ArgumentList = { "-X", "utf8", "-B", Path.Combine(path, manifest.Runtime.Entry) }
        };
        start.Environment["TOOLHUB_OUTPUT_DIR"] = output;
        foreach (var arg in args) start.ArgumentList.Add(arg);
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 Python。");
        process.StandardInput.Close();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            var stdout = CaptureAsync(process.StandardOutput, timeout.Token);
            var stderr = CaptureAsync(process.StandardError, timeout.Token);
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(timeout.Token)).WaitAsync(timeout.Token);
            var log = new StringBuilder();
            JsonElement? result = null;
            using var lines = new StringReader(await stdout);
            while (lines.ReadLine() is { } line)
            {
                if (Parse(line) is { } value) result = value;
                else log.AppendLine(line);
            }
            return new { process.ExitCode, stdout = log.ToString(), stderr = await stderr, result };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("调试超过 60 秒。");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    private static async Task<string> CaptureAsync(StreamReader reader, CancellationToken token)
    {
        // Drain both pipes even when the display limit has been reached.
        const int limit = 256 * 1024;
        var buffer = new char[4096];
        var text = new StringBuilder();
        var truncated = false;
        while (await reader.ReadAsync(buffer.AsMemory(), token) is var count && count > 0)
        {
            var take = Math.Min(count, limit - text.Length);
            text.Append(buffer, 0, take);
            truncated |= take < count;
        }
        if (truncated) text.AppendLine("…[truncated]");
        return text.ToString();
    }

    private static JsonElement? Parse(string line)
    {
        if (!line.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        try
        {
            using var doc = JsonDocument.Parse(line.AsMemory(Prefix.Length));
            var obj = doc.RootElement;
            if (obj.ValueKind == JsonValueKind.Object &&
                obj.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String &&
                obj.TryGetProperty("summary", out var summary) && summary.ValueKind == JsonValueKind.String &&
                obj.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array &&
                files.EnumerateArray().All(f => f.ValueKind == JsonValueKind.String) &&
                obj.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                return obj.Clone();
        }
        catch (JsonException) { /* Keep malformed records in stdout for diagnosis. */ }
        return null;
    }
}
