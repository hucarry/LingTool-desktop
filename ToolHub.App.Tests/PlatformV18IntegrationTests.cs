using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ToolHub.App.Models;
using ToolHub.App.Runtime;

namespace ToolHub.App.Tests;

public sealed class PlatformV18IntegrationTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("toolhub-platform-").FullName;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static JsonElement Data(object input) => JsonSerializer.SerializeToElement(input, Json);
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public async Task StudioPackageCanBeReviewedAndInstalledFromLocalRepository()
    {
        using var provider = AppServiceRegistration.BuildServiceProvider(root, Path.Combine(root, "tools.json"), Json, _ => { });
        var studio = provider.GetRequiredService<PluginStudioService>();
        var repo = provider.GetRequiredService<PluginRepositoryService>();
        var plugins = provider.GetRequiredService<PluginService>();
        const string id = "demo.tool";
        var input = Data(new { id });
        await studio.HandleAsync("create", input, default);
        var package = Data(await studio.HandleAsync("pack", input, default));
        var source = Path.GetDirectoryName(package.GetProperty("path").GetString());
        var catalog = Data(await repo.HandleAsync("refresh", Data(new { source }), default));
        var entry = Assert.Single(catalog.GetProperty("items").EnumerateArray());
        var request = new { id, version = entry.GetProperty("version"), sha256 = entry.GetProperty("sha256"),
            url = entry.GetProperty("url"), confirm = true };
        await repo.HandleAsync("install", Data(request), default);
        var path = plugins.GetRuntimeRoot(id)!;
        Assert.True(File.Exists(Path.Combine(path, "main.py")));
        Assert.Null(provider.GetRequiredService<PluginEnvironmentService>().ResolveForRun(id));
        Assert.NotNull(provider.GetRequiredService<WorkflowService>());
        File.Delete(Path.Combine(path, "main.py"));
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<PluginEnvironmentService>().ResolveForRun(id));
    }

    [Fact]
    public void IncompatiblePackageIsVisibleButCannotReplaceInstalledPlugin()
    {
        var registry = new ToolRegistry(Path.Combine(root, "tools.json"), Json);
        var plugins = new PluginService(root, registry, Json);
        var path = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
        void Write(string version, string minHubVersion) => File.WriteAllText(Path.Combine(path, "plugin.json"),
            JsonSerializer.Serialize(new { id = "demo", name = "Demo", version, minHubVersion,
                runtime = new { type = "python", entry = "main.py", environment = "isolated" } }));
        File.WriteAllText(Path.Combine(path, "main.py"), "pass");
        var request = Data(new { path, confirm = true });
        Write("1.0", "1.8.0");
        plugins.Handle("install", request);
        Write("2.0", "999.0");
        Assert.False(Data(plugins.Handle("inspect", request)).GetProperty("compatible").GetBoolean());
        Assert.Throws<InvalidOperationException>(() => plugins.Handle("install", request));
        Assert.Equal("1.0", Data(plugins.Handle("list", default))[0].GetProperty("version").GetString());
        Assert.True(HubCompatibility.IsSupported("1.8", "1.8.0"));
        Assert.Throws<InvalidDataException>(() => HubCompatibility.IsSupported("2.0", "1.0"));
    }

    [Fact]
    public void StrictInterpreterNeverFallsBackToSystemPython()
    {
        var tool = new RunnableTool { Type = "python", Path = Path.Combine(root, "main.py"), Cwd = root };
        Assert.Throws<InvalidOperationException>(() => RunCommandBuilder.Build(tool,
            new Dictionary<string, string?>(), Path.Combine(root, "missing.exe"), requireRuntime: true));
    }
}
