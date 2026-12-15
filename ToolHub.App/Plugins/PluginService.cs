using System.IO.Compression;
using System.Text.Json;
using ToolHub.App.Models;

namespace ToolHub.App;

public sealed class PluginService(string root, IToolRegistry registry, JsonSerializerOptions options)
{
    private readonly string _store = Path.Combine(Path.GetFullPath(root), "plugins");
    private readonly JsonSerializerOptions _json = new(options) { PropertyNameCaseInsensitive = true };
    private readonly object _gate = new();
    private const string Tag = "toolhub:plugin";

    private string Home(string id) => Path.Combine(_store, PluginPackage.Id(id));
    private string Current(string id) => Path.Combine(Home(id), "current");
    private string Previous(string id) => Path.Combine(Home(id), "previous");
    private string Temporary() => Path.Combine(_store, $".tmp-{Guid.NewGuid():N}");

    // A damaged installation must never be mistaken for an ordinary Python tool.
    internal string? GetRuntimeRoot(string id)
    {
        lock (_gate)
        {
            try { PluginPackage.Id(id); }
            catch (InvalidDataException) { return null; }
            if (!Directory.Exists(Home(id))) return null;
            try
            {
                var manifest = Installed(id) ?? throw new InvalidDataException("当前插件版本不存在。");
                HubCompatibility.Require(manifest);
                return Current(id);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or JsonException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"插件 {id} 文件不完整，请修复插件。{e.Message}", e);
            }
        }
    }

    public string? GetRoot(string id)
    {
        lock (_gate)
        {
            try { return Installed(id) is null ? null : Current(id); }
            catch (Exception e) when (e is InvalidDataException or IOException or JsonException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    private PluginManifest? Installed(string id, bool previous = false)
    {
        var home = Home(id);
        if (!Directory.Exists(home)) return null;
        PluginPackage.CheckLink(_store);
        PluginPackage.CheckLink(home);
        var path = previous ? Previous(id) : Current(id);
        if (!Directory.Exists(path)) return null;
        var manifest = PluginPackage.Read(path, _json);
        if (manifest.Id != id) throw new InvalidDataException("插件 ID 与目录不一致。");
        return manifest;
    }

    private ToolItem? Find(string id) => registry.GetTools().SingleOrDefault(t =>
        string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    private bool Owned(PluginManifest m, ToolItem? tool) => tool != null && tool.Id == m.Id &&
        tool.Tags.Contains(Tag) && string.Equals(tool.Path, Path.GetFullPath(m.Runtime.Entry, Current(m.Id)),
            StringComparison.OrdinalIgnoreCase);

    private ToolDefinition Definition(PluginManifest m) => new()
    {
        Id = m.Id, Name = m.Name, Type = m.Runtime.Type, Cwd = Current(m.Id),
        Path = Path.GetFullPath(m.Runtime.Entry, Current(m.Id)), Description = m.Description,
        ArgsSpec = m.ArgsSpec, Tags = string.IsNullOrWhiteSpace(m.Category) ? [Tag] : [Tag, m.Category]
    };

    private object View(PluginManifest m, bool enabled) => new
    {
        id = m.Id, name = m.Name, version = m.Version, author = m.Author ?? "", category = m.Category ?? "",
        description = m.Description ?? "", icon = m.Icon, enabled, root = Current(m.Id),
        runtime = new { type = m.Runtime.Type, entry = m.Runtime.Entry, dependencies = m.Runtime.Dependencies ?? "",
            environment = m.Runtime.Environment ?? "auto", pythonPath = m.Runtime.PythonPath },
        minHubVersion = m.MinHubVersion, maxHubVersion = m.MaxHubVersion,
        compatible = HubCompatibility.IsSupported(m.MinHubVersion, m.MaxHubVersion),
        argsSpec = m.ArgsSpec, canRollback = Directory.Exists(Previous(m.Id))
    };

    public object Handle(string action, JsonElement input)
    {
        string? Text(string key) => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(key, out var v)
            ? v.GetString() : null;
        string PathInput() => Path.GetFullPath(Text("path") ?? throw new ArgumentException("缺少 path。"));
        lock (_gate)
        {
            Directory.CreateDirectory(_store);
            PluginPackage.CheckLink(_store);
            if (action == "list")
            {
                var tools = registry.GetTools();
                var result = new List<object>();
                foreach (var dir in Directory.GetDirectories(_store).Order())
                {
                    var key = Path.GetFileName(dir);
                    if (key.StartsWith('.')) continue;
                    try
                    {
                        if (Installed(key) is { } item) result.Add(View(item, tools.Any(t => Owned(item, t))));
                    }
                    catch (Exception e) when (e is InvalidDataException or IOException or JsonException or UnauthorizedAccessException)
                    {
                        // One damaged installation must not hide other plugins.
                    }
                }
                return result.ToArray();
            }
            if ((action is "install" or "uninstall" or "rollback") && (input.ValueKind != JsonValueKind.Object ||
                !input.TryGetProperty("confirm", out var confirm) || confirm.ValueKind != JsonValueKind.True))
                throw new InvalidOperationException("请先确认插件操作 (confirm=true)。");
            if (action is "install" or "inspect") return Import(PathInput(), action == "install", Text("id"));

            var id = PluginPackage.Id(Text("id"));
            var m = Installed(id) ?? throw new InvalidOperationException("未安装该插件。");
            var tool = Find(id);
            var enabled = Owned(m, tool);
            switch (action)
            {
                case "export": return Export(id, PathInput());
                case "enable":
                    HubCompatibility.Require(m);
                    if (!enabled && tool != null) throw Conflict(id);
                    if (!enabled) registry.AddTool(Definition(m));
                    return View(m, true);
                case "disable":
                    if (enabled) registry.DeleteTools([id]);
                    return View(m, false);
                case "uninstall":
                    var trash = Temporary();
                    Directory.Move(Home(id), trash);
                    try { if (enabled) registry.DeleteTools([id]); }
                    catch { Directory.Move(trash, Home(id)); throw; }
                    Cleanup(trash);
                    return new { id, removed = true };
                case "rollback":
                    var prior = Installed(id, true) ?? throw new InvalidOperationException("没有可回滚版本。");
                    if (!enabled && tool != null) throw Conflict(id);
                    return Switch(prior, Previous(id), enabled, rollback: true);
                default: throw new ArgumentException($"未知插件操作 {action}");
            }
        }
    }

    private static InvalidOperationException Conflict(string id) => new($"已有同 ID 用户工具 {id}。");

    private object Import(string path, bool install, string? expected)
    {
        var stage = Temporary();
        Directory.CreateDirectory(stage);
        try
        {
            PluginPackage.Stage(path, stage);
            var m = PluginPackage.Read(stage, _json);
            if (!string.IsNullOrEmpty(expected) && expected != m.Id) throw new InvalidDataException("插件 ID 不匹配。");
            if (!File.Exists(Path.Combine(stage, "plugin.json")))
                File.Move(Path.Combine(stage, "manifest.json"), Path.Combine(stage, "plugin.json"));
            var old = Installed(m.Id);
            var tool = Find(m.Id);
            var enabled = old != null && Owned(old, tool);
            if (!install) return View(m, enabled);
            if (tool != null && !enabled) throw Conflict(m.Id);
            if (old != null && Version.Parse(m.Version) <= Version.Parse(old.Version))
                throw new InvalidOperationException("升级需要更高的插件版本。");
            if (old == null && Directory.Exists(Home(m.Id))) throw new IOException("安装目录已被占用。");
            return Switch(m, stage, enabled, rollback: false);
        }
        finally { Cleanup(stage); }
    }

    private object Switch(PluginManifest m, string source, bool enabled, bool rollback)
    {
        HubCompatibility.Require(m);
        var current = Current(m.Id);
        var previous = Previous(m.Id);
        var backup = Temporary();
        var outgoing = Temporary();
        var fresh = !Directory.Exists(current);
        Directory.CreateDirectory(Home(m.Id));
        // Undo successful moves in reverse order if the next move or registry write fails.
        var moves = new Stack<(string From, string To)>();
        void Move(string from, string to)
        {
            Directory.Move(from, to);
            moves.Push((from, to));
        }
        try
        {
            if (!rollback && Directory.Exists(previous)) Move(previous, backup);
            if (!fresh) Move(current, outgoing);
            Move(source, current);
            if (!fresh) Move(outgoing, previous);
            if (fresh) registry.AddTool(Definition(m));
            else if (enabled) registry.UpdateTool(Definition(m));
        }
        catch
        {
            foreach (var (from, to) in moves) Directory.Move(to, from);
            if (fresh) Directory.Delete(Home(m.Id));
            throw;
        }
        Cleanup(backup);
        return View(m, fresh || enabled);
    }

    private static void Cleanup(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("插件临时目录未清理 {0}: {1}", path, e.Message);
        }
    }

    private object Export(string id, string path)
    {
        if (Directory.Exists(path)) path = Path.Combine(path, id + ".toolhub");
        if (path.StartsWith(_store + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请导出到插件存储目录外。");
        var temp = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                var root = Current(id);
                foreach (var file in PluginPackage.Files(root))
                    archive.CreateEntryFromFile(file, Path.GetRelativePath(root, file).Replace('\\', '/'));
            }
            File.Move(temp, path);
            return new { id, path };
        }
        finally { File.Delete(temp); }
    }
}
