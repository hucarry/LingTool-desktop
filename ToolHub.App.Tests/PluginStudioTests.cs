using System.Runtime.CompilerServices;
using System.Text.Json;

namespace ToolHub.App.Tests;

public sealed class PluginStudioTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("studio test ").FullName;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    public void Dispose() => Directory.Delete(_root, true);

    private async Task<JsonElement> Run(string action, object input, CancellationToken token = default) =>
        JsonSerializer.SerializeToElement(await new PluginStudioService(_root).HandleAsync(action,
            JsonSerializer.SerializeToElement(input), token), _json);

    private static string Example(string name, [CallerFilePath] string source = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(source)!, "..", "examples", "sdk", name + ".py"))
            .ReplaceLineEndings().TrimEnd();

    [Theory]
    [InlineData("hello")]
    [InlineData("stats")]
    [InlineData("export")]
    public async Task ExamplesRunAndRoundTripThroughPluginPackage(string template)
    {
        var project = await Run("create", new { id = "demo", name = "测试", template });
        var path = project.GetProperty("path").GetString()!;
        Assert.Equal(Example(template), File.ReadAllText(Path.Combine(path, "main.py")).ReplaceLineEndings().TrimEnd());
        Assert.Equal(Example("toolhub"), File.ReadAllText(Path.Combine(path, "toolhub.py")).ReplaceLineEndings().TrimEnd());
        Assert.Equal("demo", (await Run("list", new { })).GetProperty("projects")[0].GetProperty("id").GetString());
        const string value = "张 三\n\"example\" & more";
        var debug = await Run("debug", new { id = "demo", args = new[] { value }, confirm = true });
        Assert.Equal(0, debug.GetProperty("exitCode").GetInt32());
        Assert.Equal("", debug.GetProperty("stdout").GetString());
        Assert.Equal("", debug.GetProperty("stderr").GetString());
        var result = debug.GetProperty("result");
        var data = result.GetProperty("data");
        if (template == "hello") Assert.Equal(value, data.GetProperty("name").GetString());
        if (template == "stats") Assert.Equal(2, data.GetProperty("lines").GetInt32());
        if (template == "export") Assert.Equal(value, File.ReadAllText(result.GetProperty("files")[0].GetString()!));
        var package = (await Run("pack", new { id = "demo" })).GetProperty("path").GetString()!;
        Assert.EndsWith(".toolhub", package);
        var staging = Path.Combine(_root, "unpacked");
        PluginPackage.Stage(package, staging);
        Assert.Equal("测试", PluginPackage.Read(staging, _json).Name);
        Assert.Equal(3, PluginPackage.Files(staging).Count());
    }

    [Fact]
    public async Task InvalidProjectsDoNotOverwriteOrEscape()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Run("create", new { id = "../demo" }));
        await Assert.ThrowsAsync<InvalidDataException>(() => Run("create", new { id = "demo", version = "bad" }));
        var project = await Run("create", new { id = "demo" });
        await Assert.ThrowsAsync<IOException>(() => Run("create", new { id = "demo" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("debug", new { id = "demo" }));
        File.Delete(Path.Combine(project.GetProperty("path").GetString()!, "main.py"));
        await Assert.ThrowsAsync<InvalidDataException>(() => Run("pack", new { id = "demo" }));
        Assert.Empty((await Run("list", new { })).GetProperty("projects").EnumerateArray());
    }

    [Fact]
    public async Task MalformedMarkersStayInLogsAndExitCodeIsPreserved()
    {
        var path = (await Run("create", new { id = "demo" })).GetProperty("path").GetString()!;
        File.WriteAllText(Path.Combine(path, "main.py"), """
            import sys
            print('TOOLHUB_RESULT:invalid')
            print('TOOLHUB_RESULT:{}')
            print('failed', file=sys.stderr)
            sys.exit(7)
            """);
        var run = await Run("debug", new { id = "demo", confirm = true });
        Assert.Equal(7, run.GetProperty("exitCode").GetInt32());
        Assert.Equal(JsonValueKind.Null, run.GetProperty("result").ValueKind);
        Assert.Contains("invalid", run.GetProperty("stdout").GetString());
        Assert.Contains("{}", run.GetProperty("stdout").GetString());
        Assert.Contains("failed", run.GetProperty("stderr").GetString());
    }

    [Fact]
    public async Task DebugCanBeCancelled()
    {
        var path = (await Run("create", new { id = "demo" })).GetProperty("path").GetString()!;
        File.WriteAllText(Path.Combine(path, "main.py"), "import time\ntime.sleep(90)");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Run("debug", new { id = "demo", confirm = true }, cancellation.Token));
    }
}
