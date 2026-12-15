using System.IO.Compression;
using System.Text.Json;
using ToolHub.App;
using Xunit;

namespace ToolHub.App.Tests;

public sealed class EnvironmentServiceTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ToolHub tests ").FullName;
    private readonly PluginEnvironmentService service;
    public EnvironmentServiceTests()
    {
        service = new(root, id => id is "demo" or "other" ? root : null);
        Manifest("python", "requirements.txt");
        File.WriteAllText(Path.Combine(root, "requirements.txt"), "--no-index\n# offline\n");
    }
    private void Manifest(string type, string dependencies) => File.WriteAllText(Path.Combine(root, "plugin.json"),
        JsonSerializer.Serialize(new { runtime = new { type, entry = "main.py", dependencies } }));
    private async Task<JsonElement> Call(string action, object? input = null) => JsonSerializer.SerializeToElement(
        await service.HandleAsync(action, JsonSerializer.SerializeToElement(input ?? new { id = "demo" }), default));
    private async Task Wait(string expected = "succeeded")
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        JsonElement status;
        do { await Task.Delay(100, timeout.Token); status = await Call("status"); }
        while (status.GetProperty("state").GetString() == "running");
        Assert.True(status.GetProperty("state").GetString() == expected, status.ToString());
    }
    [Fact]
    public async Task OfflineLifecycle()
    {
        Assert.Null(service.ResolvePython("demo"));
        Assert.NotEmpty((await Call("interpreters")).EnumerateArray());
        await Call("create");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call("create"));
        await Wait();
        var python = service.ResolvePython("demo");
        Assert.True(File.Exists(python));
        Assert.StartsWith(root, python);
        Assert.Null(service.ResolvePython("other"));
        Assert.Equal(python, new PluginEnvironmentService(root, _ => root).ResolvePython("demo"));
        Assert.Contains((await Call("packages")).EnumerateArray(), x => x.GetProperty("name").GetString() == "pip");
        const string wheel = "offline_demo-1.0-py3-none-any.whl";
        using (var zip = ZipFile.Open(Path.Combine(root, wheel), ZipArchiveMode.Create))
        {
            void Write(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry("offline_demo-1.0.dist-info/" + name).Open());
                writer.Write(content);
            }
            Write("METADATA", "Metadata-Version: 2.1\nName: offline-demo\nVersion: 1.0\n");
            Write("WHEEL", "Wheel-Version: 1.0\nRoot-Is-Purelib: true\nTag: py3-none-any\n");
            Write("RECORD", "offline_demo-1.0.dist-info/METADATA,,\noffline_demo-1.0.dist-info/WHEEL,,\noffline_demo-1.0.dist-info/RECORD,,\n");
        }
        File.AppendAllText(Path.Combine(root, "requirements.txt"), wheel + "\n");
        Assert.True((await Call("status")).GetProperty("changed").GetBoolean());
        await Call("install");
        await Wait();
        Assert.False((await Call("status")).GetProperty("changed").GetBoolean());
        Assert.Contains("offline-demo", (await Call("packages")).ToString());
        await Call("uninstall", new { id = "demo", package = "offline-demo" });
        await Wait();
        Assert.DoesNotContain("offline-demo", (await Call("packages")).ToString());
        File.AppendAllText(Path.Combine(root, "requirements.txt"), "invalid!!!\n");
        await Call("rebuild");
        await Wait("failed");
        Assert.Equal(python, service.ResolvePython("demo"));
        Manifest("python", "");
        await Call("rebuild", new { id = "demo", python });
        await Wait();
        Assert.False(File.Exists(python));
        Assert.True(File.Exists(service.ResolvePython("demo")));
        await Call("delete");
        await Wait();
        Assert.Null(service.ResolvePython("demo"));
        Assert.True(File.Exists(Path.Combine(root, "plugin.json")));
    }
    [Fact]
    public async Task CancelAndRetry()
    {
        Assert.NotEmpty((await Call("interpreters")).EnumerateArray());
        await Call("create");
        await Call("cancel");
        await Wait("cancelled");
        Assert.Null(service.ResolvePython("demo"));
        await Call("delete");
        await Wait();
    }
    [Theory]
    [InlineData("python", "../outside.txt")]
    [InlineData("python", "/absolute.txt")]
    [InlineData("node", "")]
    public async Task RejectInvalidManifest(string type, string path)
    {
        Manifest(type, path);
        await Assert.ThrowsAsync<ArgumentException>(() => Call("create"));
        Assert.Null(service.ResolvePython("demo"));
    }
    [Fact]
    public async Task InvalidInputs()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Call("status", new { id = "unknown" }));
        await Assert.ThrowsAsync<ArgumentException>(() => Call("add", new { id = "demo", package = "--user" }));
        await Assert.ThrowsAsync<ArgumentException>(() => Call("uninstall", new { id = "demo", package = "pip" }));
        Manifest("python", "missing.txt");
        Assert.True((await Call("status")).GetProperty("missing").GetBoolean());
        await Call("create");
        await Wait("failed");
    }
    public void Dispose() => Directory.Delete(root, true);
}
