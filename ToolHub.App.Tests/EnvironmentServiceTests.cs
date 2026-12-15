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
    private void Manifest(string type, string dependencies, string? environment = null, string? pythonPath = null) => File.WriteAllText(Path.Combine(root, "plugin.json"),
        JsonSerializer.Serialize(new { runtime = new { type, entry = "main.py", dependencies, environment, pythonPath } }));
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
        Assert.Equal(python, service.ResolveForRun("demo"));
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
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
        Assert.Equal(python, service.ResolvePython("demo"));
        await Call("install");
        await Wait();
        Assert.False((await Call("status")).GetProperty("changed").GetBoolean());
        Assert.Equal(python, service.ResolveForRun("demo"));
        Assert.Contains("offline-demo", (await Call("packages")).ToString());
        await Call("uninstall", new { id = "demo", package = "offline-demo" });
        await Wait();
        Assert.DoesNotContain("offline-demo", (await Call("packages")).ToString());
        File.AppendAllText(Path.Combine(root, "requirements.txt"), "invalid!!!\n");
        await Call("repair");
        await Wait("failed");
        Assert.Equal(python, service.ResolvePython("demo"));
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
        Manifest("python", "");
        Assert.Equal("changed", (await Call("status")).GetProperty("issue").GetString());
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
    [Fact]
    public async Task PolicyAndCustomInterpreter()
    {
        Assert.Null(service.ResolveForRun("unknown"));
        Assert.Null(service.ResolveForRun("demo"));
        var python = (await Call("interpreters"))[0].GetString();
        Manifest("python", "", "custom", python);
        Assert.Equal(python, service.ResolveForRun("demo"));
        Assert.Null(service.ResolvePython("demo"));
        var invalid = Path.Combine(root, "python.exe");
        File.WriteAllText(invalid, "not executable");
        foreach (var path in new[] { null, "python", invalid, Path.Combine(root, "missing.exe") })
        {
            Manifest("python", "", "custom", path);
            Assert.Contains("pythonPath", Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo")).Message);
            Assert.False((await Call("status")).GetProperty("canRepair").GetBoolean());
        }
        Manifest("python", "", "invalid");
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
    }

    [Fact]
    public async Task UnstartableIsolatedInterpreterNeverFallsBack()
    {
        Manifest("python", "", "isolated");
        var generation = Guid.NewGuid();
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("demo"u8))[..32];
        var home = Path.Combine(root, "environments", key);
        var folder = Path.Combine(home, generation.ToString("N"));
        var python = Path.Combine(folder, OperatingSystem.IsWindows() ? "Scripts/python.exe" : "bin/python");
        Directory.CreateDirectory(Path.GetDirectoryName(python)!);
        File.WriteAllText(python, "invalid");
        File.WriteAllText(Path.Combine(folder, "pyvenv.cfg"), "");
        File.WriteAllText(Path.Combine(home, "active.json"), JsonSerializer.Serialize(new {
            Generation = generation, BasePython = (await Call("interpreters"))[0].GetString(), Version = "test"
        }));
        Assert.Equal(python, service.ResolvePython("demo"));
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
        Assert.Equal("broken", (await Call("status")).GetProperty("issue").GetString());
    }

    [Fact]
    public async Task RepairRequiredAndBrokenEnvironments()
    {
        Manifest("python", "requirements.txt", "isolated");
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
        Assert.Equal("required", (await Call("status")).GetProperty("issue").GetString());
        await Call("repair");
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
        await Wait();
        var python = service.ResolveForRun("demo");
        Assert.True(File.Exists(python));
        Manifest("python", "missing.txt", "auto");
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call("repair"));
        Manifest("python", "requirements.txt");
        File.Delete(python!);
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
        Assert.Equal("broken", (await Call("status")).GetProperty("issue").GetString());
        Manifest("python", "requirements.txt", "shared");
        Assert.Null(service.ResolveForRun("demo"));
        Manifest("python", "requirements.txt");
        var pointer = Directory.GetFiles(root, "active.json", SearchOption.AllDirectories).Single();
        File.Delete(pointer);
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
        File.WriteAllText(pointer, "{");
        Assert.Throws<InvalidOperationException>(() => service.ResolveForRun("demo"));
        Assert.True((await Call("status")).GetProperty("canRepair").GetBoolean());
        await Call("repair");
        await Wait();
        Assert.True(File.Exists(service.ResolveForRun("demo")));
    }

    [Fact]
    public async Task StatusPollingDuringDeletionDoesNotBlockPointerRemoval()
    {
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("demo"u8))[..32];
        var home = Directory.CreateDirectory(Path.Combine(root, "environments", key));
        var pointer = Path.Combine(home.FullName, "active.json");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        for (int round = 0; round < 12; round++)
        {
            File.WriteAllText(pointer, JsonSerializer.Serialize(new { Generation = Guid.NewGuid(), BasePython = "missing", Version = "test" }));
            await Call("delete");
            var readers = Enumerable.Range(0, 4).Select(async _ =>
            {
                JsonElement state;
                do
                {
                    await Task.Delay(1, timeout.Token);
                    state = await Call("status");
                } while (state.GetProperty("state").GetString() == "running");
                Assert.Equal("succeeded", state.GetProperty("state").GetString());
            });
            await Task.WhenAll(readers);
            Assert.False(File.Exists(pointer));
        }
    }

    public void Dispose() => Directory.Delete(root, true);
}
