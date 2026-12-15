using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed record PluginRuntime(string Type, string Entry, string? Dependencies = null,
    string? Environment = null, string? PythonPath = null);

internal sealed record PluginManifest(string Id, string Name, string Version, PluginRuntime Runtime,
    string? Author = null, string? Category = null, string? Description = null, string? Icon = null,
    ArgsSpecV1? ArgsSpec = null, string? MinHubVersion = null, string? MaxHubVersion = null);

internal static class PluginPackage
{
    private const int MaxEntries = 4096;
    private const int MaxSize = 256 * 1024 * 1024;
    private static readonly Regex Device = new(@"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Id(string? id)
    {
        if (id is null || !Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z") ||
            id.EndsWith('.') || Device.IsMatch(id))
            throw new InvalidDataException("无效的插件 ID。");
        return id;
    }

    public static void CheckLink(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("插件目录不允许链接或重解析点。");
    }

    private static string Relative(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 512)
            throw new InvalidDataException("插件路径为空或过长。");
        var parts = path.Replace('\\', '/').Split('/');
        if (parts.Length > 32 || parts.Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ') ||
            p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p.Contains(':') || Device.IsMatch(p)))
            throw new InvalidDataException($"非法插件路径 {path}");
        return string.Join('/', parts);
    }

    private static string ExistingFile(string root, string relative)
    {
        var path = root;
        foreach (var part in Relative(relative).Split('/'))
        {
            path = Path.Combine(path, part);
            if (!Path.Exists(path)) throw new InvalidDataException($"插件缺少文件 {relative}");
            CheckLink(path);
        }
        if (!File.Exists(path)) throw new InvalidDataException($"需要常规文件 {relative}");
        return path;
    }

    public static PluginManifest Read(string root, JsonSerializerOptions options)
    {
        CheckLink(root);
        var names = new[] { "plugin.json", "manifest.json" }.Where(n => File.Exists(Path.Combine(root, n))).ToArray();
        if (names.Length != 1) throw new InvalidDataException("包根目录须有且仅有一个插件清单。");
        var file = ExistingFile(root, names[0]);
        if (new FileInfo(file).Length > 256 * 1024) throw new InvalidDataException("插件清单过大。");
        var m = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(file), options)
            ?? throw new InvalidDataException("空插件清单。");
        Id(m.Id);
        if (string.IsNullOrWhiteSpace(m.Name) || m.Name.Length > 200 || !Version.TryParse(m.Version, out _) ||
            m.Runtime?.Type is not ("python" or "node" or "executable" or "command") ||
            m.Name.Any(char.IsControl) || m.ArgsSpec?.Fields?.Any(f => f == null || string.IsNullOrWhiteSpace(f.Name)) == true ||
            m.ArgsSpec?.Argv?.Any(t => t == null) == true ||
            m.ArgsSpec is { Version: not 1 } or { Fields: null } or { Argv: null })
            throw new InvalidDataException("请检查插件名称、版本、运行时及 argsSpec。");
        _ = HubCompatibility.IsSupported(m.MinHubVersion, m.MaxHubVersion);
        if (m.Runtime.Environment is not (null or "auto" or "shared" or "isolated" or "custom") ||
            (m.Runtime.Environment == "custom" && string.IsNullOrWhiteSpace(m.Runtime.PythonPath)) ||
            (m.Runtime.Type != "python" && (m.Runtime.Environment != null || m.Runtime.PythonPath != null)))
            throw new InvalidDataException("请检查 Python 环境策略及解释器路径。");
        ExistingFile(root, m.Runtime.Entry);
        if (!string.IsNullOrEmpty(m.Runtime.Dependencies)) ExistingFile(root, m.Runtime.Dependencies);
        var icon = "";
        if (!string.IsNullOrEmpty(m.Icon))
        {
            var image = ExistingFile(root, m.Icon);
            var mime = Path.GetExtension(image).ToLowerInvariant() switch
            {
                ".png" => "png", ".jpg" or ".jpeg" => "jpeg", ".webp" => "webp", ".gif" => "gif",
                ".ico" => "x-icon", _ => throw new InvalidDataException("不支持的插件图标格式。")
            };
            if (new FileInfo(image).Length > 512 * 1024) throw new InvalidDataException("插件图标过大。");
            icon = $"data:image/{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(image))}";
        }
        return m with { Icon = icon, Runtime = m.Runtime with { Entry = Relative(m.Runtime.Entry) } };
    }

    // Only write into a newly created private staging directory, never over installed files.
    public static void Stage(string source, string target)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining = MaxSize;
        void Copy(string name, long length, Func<Stream>? open)
        {
            var relative = Relative(name);
            if (!seen.Add(relative) || seen.Count > MaxEntries || length > remaining)
                throw new InvalidDataException("插件含重复路径或超出容量限制。");
            var path = Path.Combine(target, relative);
            if (open is null)
            {
                Directory.CreateDirectory(path);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var input = open();
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            var buffer = new byte[32768];
            int n;
            while ((n = input.Read(buffer)) > 0)
            {
                if ((remaining -= n) < 0 || output.Length + n > length)
                    throw new InvalidDataException("插件解包超出限制。");
                output.Write(buffer, 0, n);
            }
            if (output.Length != length) throw new InvalidDataException("插件文件不完整。");
        }

        CheckLink(source);
        if (Directory.Exists(source))
        {
            var relative = Path.GetRelativePath(source, target);
            if (!Path.IsPathRooted(relative) && relative.Split(Path.DirectorySeparatorChar)[0] != "..")
                throw new InvalidDataException("插件源目录不能包含安装目录。");
            foreach (var file in Files(source))
                Copy(Path.GetRelativePath(source, file), new FileInfo(file).Length, () => File.OpenRead(file));
            return;
        }
        if (new FileInfo(source).Length > MaxSize + 4 * 1024 * 1024) throw new InvalidDataException("压缩包过大。");
        using var archive = ZipFile.OpenRead(source);
        foreach (var entry in archive.Entries)
        {
            var mode = (entry.ExternalAttributes >> 16) & 0xf000;
            if (mode is not (0 or 0x8000 or 0x4000) || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("压缩包包含链接或特殊文件。");
            var name = entry.FullName.Replace('\\', '/');
            if (name.EndsWith('/')) Copy(name[..^1], entry.Length, null);
            else Copy(name, entry.Length, entry.Open);
        }
    }

    public static IEnumerable<string> Files(string root)
    {
        CheckLink(root);
        var pending = new Stack<string>();
        pending.Push(root);
        int count = 0;
        while (pending.TryPop(out var dir))
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(dir))
            {
                if (++count > MaxEntries) throw new InvalidDataException("插件目录项目过多。");
                CheckLink(path);
                Relative(Path.GetRelativePath(root, path));
                if (Directory.Exists(path)) pending.Push(path);
                else yield return path;
            }
        }
    }
}
