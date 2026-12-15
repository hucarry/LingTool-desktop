using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using ToolHub.App.Models;

namespace ToolHub.App;

public sealed class PluginStudioService(string root)
{
    private readonly string _home = Path.Combine(Path.GetFullPath(root), "studio");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private string Folder(string name)
    {
        Directory.CreateDirectory(_home);
        PluginPackage.CheckLink(_home);
        var path = Directory.CreateDirectory(Path.Combine(_home, name)).FullName;
        PluginPackage.CheckLink(path);
        return path;
    }

    public async Task<object> HandleAsync(string action, JsonElement input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var projects = Folder("projects");
        if (action == "list") return new
        {
            projects = Directory.EnumerateDirectories(projects).Order().Select(Describe).OfType<Project>().ToArray(),
            examples = StudioTemplates.Examples.Select(e => new { e.Id, e.Name, e.English, e.Sample }).ToArray()
        };
        if (action is not ("create" or "pack" or "debug")) throw new ArgumentException("未知工作室操作。");
        var id = PluginPackage.Id(input.GetProperty("id").GetString());
        var path = Path.Combine(projects, id);
        if (action == "create") return Create(path, id, input);
        if (action == "pack") return await Task.Run(() => Pack(path, id, token), token);
        if (!input.TryGetProperty("confirm", out var confirm) || confirm.ValueKind != JsonValueKind.True)
            throw new InvalidOperationException("请先确认信任该项目。");
        var manifest = Read(path, id);
        var args = input.TryGetProperty("args", out var argv) ? argv.EnumerateArray()
            .Select(a => a.GetString() ?? throw new ArgumentException("参数必须为字符串。")).ToArray() : [];
        return await StudioDebugger.RunAsync(path, manifest, args, Folder("output"), token);
    }

    private static PluginManifest Read(string path, string id)
    {
        var manifest = PluginPackage.Read(path, Json);
        if (manifest.Id != id) throw new InvalidDataException("插件 ID 与项目目录不一致。");
        return manifest;
    }

    private sealed record Project(string Id, string Name, string Version, string Path, string Sample);

    private static Project? Describe(string path)
    {
        try
        {
            var m = Read(path, Path.GetFileName(path));
            return new(m.Id, m.Name, m.Version, path, m.ArgsSpec?.Fields.FirstOrDefault()?.DefaultValue ?? "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            // A manifest being edited must not prevent other projects from loading.
            return null;
        }
    }

    private Project Create(string path, string id, JsonElement input)
    {
        if (Path.Exists(path)) throw new IOException("项目已存在，请更换插件 ID。");
        string? Text(string key) => input.TryGetProperty(key, out var field) ? field.GetString()?.Trim() : null;
        var example = StudioTemplates.Examples.SingleOrDefault(e => e.Id == (Text("template") ?? "hello"))
            ?? throw new ArgumentException("未知示例。");
        var manifest = new PluginManifest(id, Text("name") ?? id, Text("version") ?? "1.0.0",
            new PluginRuntime("python", "main.py"), Text("author"), Text("category"), Text("description"),
            ArgsSpec: new ArgsSpecV1
            {
                Fields = [new() { Name = "text", Label = "Text", DefaultValue = example.Sample }],
                Argv = [new() { Kind = "field", Field = "text" }]
            });
        var temp = Folder($".create-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(Path.Combine(temp, "plugin.json"), JsonSerializer.Serialize(manifest, Json));
            File.WriteAllText(Path.Combine(temp, "main.py"), example.Source + "\n");
            File.WriteAllText(Path.Combine(temp, "toolhub.py"), StudioTemplates.Toolhub + "\n");
            Read(temp, id);
            Directory.Move(temp, path);
            return new(id, manifest.Name, manifest.Version, path, example.Sample);
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    private object Pack(string path, string id, CancellationToken token)
    {
        var dist = Folder("dist");
        var temp = Folder($".pack-{Guid.NewGuid():N}");
        try
        {
            var snapshot = Path.Combine(temp, "source");
            PluginPackage.Stage(path, snapshot);
            var manifest = Read(snapshot, id);
            token.ThrowIfCancellationRequested();
            var archive = Path.Combine(temp, "package.zip");
            ZipFile.CreateFromDirectory(snapshot, archive);
            token.ThrowIfCancellationRequested();
            var destination = Path.Combine(dist, $"{id}-{Version.Parse(manifest.Version)}.toolhub");
            File.Move(archive, destination, true);
            return new { path = destination, size = new FileInfo(destination).Length };
        }
        finally { Directory.Delete(temp, true); }
    }
}
