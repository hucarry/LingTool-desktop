using System.IO.Compression;
using System.Text.Json;
using ToolHub.App.Models;

namespace ToolHub.App.Tests;

public sealed class PluginServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("toolhub-plugin-").FullName;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private readonly ToolRegistry _registry;
    private readonly PluginService _service;

    public PluginServiceTests()
    {
        _registry = new ToolRegistry(Path.Combine(_root, "tools.json"), _json);
        _service = new PluginService(_root, _registry, _json);
    }

    public void Dispose() => Directory.Delete(_root, true);

    private JsonElement Run(string action, string? path = null, bool confirm = true, string id = "demo") =>
        JsonSerializer.SerializeToElement(_service.Handle(action, JsonSerializer.SerializeToElement(new { id, path, confirm })), _json);

    private string Package(string version = "1.0", string entry = "main.py", string description = "Example", string dependencies = "requirements.txt")
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, version)).FullName;
        File.WriteAllText(Path.Combine(dir, "plugin.json"), JsonSerializer.Serialize(new
        {
            id = "demo", name = "Demo", version, icon = "test.png", author = "Test", category = "Examples", description,
            runtime = new { type = "python", entry, dependencies },
            argsSpec = new { version = 1, fields = new[] { new { name = "text" } }, argv = new[] { new { kind = "field", field = "text" } } }
        }));
        File.WriteAllText(Path.Combine(dir, "requirements.txt"), "# no dependencies");
        File.WriteAllBytes(Path.Combine(dir, "test.png"), [1, 2, 3]);
        if (entry is "main.py" or "next.py") File.WriteAllText(Path.Combine(dir, entry), version);
        return dir;
    }

    private static string Example([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "examples", "hello-python"));

    [Fact]
    public void TemplateInstallsFromToolhubPackageWithoutExplicitId()
    {
        var path = Path.Combine(_root, "hello.toolhub");
        ZipFile.CreateFromDirectory(Example(), path);
        var input = JsonSerializer.SerializeToElement(new { path, confirm = true });
        var preview = JsonSerializer.SerializeToElement(_service.Handle("inspect", input));
        Assert.StartsWith("data:image/png;base64,", preview.GetProperty("icon").GetString());
        _service.Handle("install", input);
        var tool = Assert.Single(_registry.GetTools());
        Assert.Equal("example.hello-python", tool.Id);
        Assert.Equal("ToolHub", Assert.Single(tool.ArgsSpec!.Fields).DefaultValue);
        var root = _service.GetRoot(tool.Id)!;
        Assert.True(File.Exists(Path.Combine(root, "plugin.json")));
        Assert.True(File.Exists(Path.Combine(root, preview.GetProperty("runtime").GetProperty("dependencies").GetString()!)));
        Assert.True(tool.Valid);
    }

    [Fact]
    public void InspectInstallExportAndReinstall()
    {
        var source = Package();
        var preview = Run("inspect", source);
        Assert.Equal("demo", preview.GetProperty("id").GetString());
        Assert.Equal("data:image/png;base64,AQID", preview.GetProperty("icon").GetString());
        Assert.Equal("requirements.txt", preview.GetProperty("runtime").GetProperty("dependencies").GetString());
        Assert.Null(_service.GetRoot("demo"));
        Assert.Empty(_registry.GetTools());
        var item = Run("install", source);
        Assert.Equal(item.GetRawText(), Run("list")[0].GetRawText());
        var root = _service.GetRoot("demo")!;
        Assert.True(Path.IsPathFullyQualified(root));
        Assert.Equal(root, preview.GetProperty("root").GetString());
        var tool = Assert.Single(_registry.GetTools());
        Assert.Equal("demo", tool.Id);
        Assert.Equal("text", Assert.Single(tool.ArgsSpec!.Fields).Name);
        Assert.Equal(Path.Combine(root, "main.py"), tool.Path);
        var zip = Path.Combine(_root, "demo.zip");
        Run("export", zip);
        Assert.Throws<IOException>(() => Run("export", zip));
        Run("uninstall");
        Assert.Null(_service.GetRoot("demo"));
        Assert.Empty(_registry.GetTools());
        Assert.Equal("1.0", Run("install", zip).GetProperty("version").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpgradeAndRollbackPreserveState(bool enabled)
    {
        Run("install", Package());
        if (!enabled) Run("disable");
        var v2 = Package("2.0", "next.py");
        Run("install", v2);
        Assert.Throws<InvalidOperationException>(() => Run("install", v2));
        Assert.Throws<InvalidOperationException>(() => Run("install", Package()));
        if (enabled) Assert.EndsWith("next.py", Assert.Single(_registry.GetTools()).Path);
        else Assert.Empty(_registry.GetTools());
        var result = Run("rollback");
        Assert.Equal("1.0", result.GetProperty("version").GetString());
        Assert.Equal(enabled, result.GetProperty("enabled").GetBoolean());
        Run("enable");
        Assert.EndsWith("main.py", Assert.Single(_registry.GetTools()).Path);
        var restarted = new PluginService(_root, new ToolRegistry(Path.Combine(_root, "tools.json"), _json), _json);
        Assert.Equal(_service.GetRoot("demo"), restarted.GetRoot("demo"));
        Assert.True(JsonSerializer.SerializeToElement(restarted.Handle("list", default))[0].GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public void RegistryFailureRestoresBothVersions()
    {
        Run("install", Package());
        Run("install", Package("2.0"));
        Assert.Throws<InvalidOperationException>(() => Run("install", Package("3.0", description: new string('x', 1001))));
        Assert.Equal("2.0", File.ReadAllText(Assert.Single(_registry.GetTools()).Path));
        Assert.Equal("1.0", Run("rollback").GetProperty("version").GetString());
    }

    [Fact]
    public void UserToolIsNeverReplacedOrDeleted()
    {
        var dir = Package();
        var user = new ToolDefinition { Id = "DEMO", Name = "User", Type = "python", Path = Path.Combine(dir, "main.py") };
        _registry.AddTool(user);
        Assert.Throws<InvalidOperationException>(() => Run("install", dir));
        _registry.DeleteTools([user.Id]);
        Run("install", dir);
        _registry.DeleteTools(["demo"]);
        user.Id = "demo";
        _registry.AddTool(user);
        Assert.Throws<InvalidOperationException>(() => Run("enable"));
        Assert.Throws<InvalidOperationException>(() => Run("install", Package("2.0")));
        Run("disable");
        Run("uninstall");
        Assert.Equal("User", Assert.Single(_registry.GetTools()).Name);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("..\\escape")]
    [InlineData("/root")]
    [InlineData("C:/outside")]
    [InlineData("a:stream")]
    [InlineData("nul.txt")]
    [InlineData("a./x")]
    [InlineData("MAIN.PY")]
    [InlineData("link")]
    public void RejectUnsafeArchives(string name)
    {
        var zip = Path.Combine(_root, "bad.zip");
        ZipFile.CreateFromDirectory(Package(), zip);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry(name);
            if (name == "link") entry.ExternalAttributes = 0xa1ff << 16;
        }
        Assert.Throws<InvalidDataException>(() => Run("install", zip));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_root, "plugins")));
        Assert.Empty(_registry.GetTools());
    }

    [Fact]
    public void ConfirmAndManifestChecksPrecedeMutation()
    {
        Assert.Throws<InvalidOperationException>(() => Run("install", Package(), false));
        Assert.Throws<InvalidDataException>(() => Run("inspect", Package("2.0", "../tools.json")));
        Assert.Throws<InvalidDataException>(() => Run("install", Package("3.0", "missing.py")));
        Assert.Throws<InvalidDataException>(() => Run("install", Package("4.0", dependencies: "../tools.json")));
        Assert.Null(_service.GetRoot("../demo"));
        Run("install", Package());
        Assert.Throws<InvalidOperationException>(() => Run("uninstall", confirm: false));
        Assert.Throws<InvalidOperationException>(() => Run("rollback", confirm: false));
        Assert.Single(_registry.GetTools());
    }
}
