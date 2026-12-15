using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ToolHub.App;

public sealed class PluginRepositoryService(string root, PluginService plugins, IHttpClientFactory clients)
{
    private const int MaxItems = 500;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1);
    private readonly string _favorites = Path.Combine(Path.GetFullPath(root), "repository-favorites.json");
    private string _source = "";
    private List<Entry> _entries = [];
    private List<string> _warnings = [];

    private sealed record Entry(string Id, string Name, string Version, string Url, string Sha256,
        string? Category = null, string? Author = null, string? Description = null,
        string? MinHubVersion = null, string? MaxHubVersion = null);
    private sealed record Index(Entry[] Plugins);

    public async Task<object> HandleAsync(string action, JsonElement input, CancellationToken token)
    {
        string Required(string key) => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(key, out var value)
            && value.GetString() is { Length: > 0 } s ? s : throw new ArgumentException($"缺少 {key}。");
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var favorites = File.Exists(_favorites)
                ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(_favorites)) ?? [] : [];
            switch (action)
            {
                case "list": break;
                case "refresh":
                case "checkUpdates":
                    var source = action == "refresh" ? Required("source").Trim() : _source;
                    var warnings = new List<string>();
                    if (string.IsNullOrEmpty(source)) throw new InvalidOperationException("请先加载仓库。");
                    var entries = Path.IsPathFullyQualified(source) && !Path.GetFullPath(source).StartsWith(@"\\")
                        ? await Task.Run(() => Local(Path.GetFullPath(source), warnings, token), token)
                        : await Remote(Https(source), token);
                    token.ThrowIfCancellationRequested();
                    _entries = entries;
                    _warnings = warnings;
                    _source = source;
                    break;
                case "favorite":
                    var id = PluginPackage.Id(Required("id"));
                    if (input.GetProperty("favorite").GetBoolean()) favorites.Add(id);
                    else favorites.Remove(id);
                    Directory.CreateDirectory(Path.GetDirectoryName(_favorites)!);
                    var temp = _favorites + ".tmp-" + Guid.NewGuid().ToString("N");
                    try
                    {
                        File.WriteAllText(temp, JsonSerializer.Serialize(favorites));
                        File.Move(temp, _favorites, true);
                    }
                    finally { File.Delete(temp); }
                    break;
                case "install":
                    if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("confirm", out var confirm)
                        || confirm.ValueKind != JsonValueKind.True) throw new InvalidOperationException("请先确认安装。");
                    var item = _entries.SingleOrDefault(e => e.Id == Required("id") && e.Version == Required("version")
                        && e.Sha256 == Required("sha256") && e.Url == Required("url"))
                        ?? throw new InvalidOperationException("仓库条目已变化，请刷新后重新确认。");
                    if (!HubCompatibility.IsSupported(item.MinHubVersion, item.MaxHubVersion))
                        throw new InvalidOperationException("插件与当前 ToolHub 不兼容。");
                    return await Install(item, token);
                default: throw new ArgumentException("未知仓库操作。");
            }
            var installed = JsonSerializer.SerializeToElement(plugins.Handle("list", default)).EnumerateArray()
                .ToDictionary(p => p.GetProperty("id").GetString()!, p => p.GetProperty("version").GetString()!);
            var items = _entries.Select(e =>
            {
                var current = installed.GetValueOrDefault(e.Id);
                var compatible = HubCompatibility.IsSupported(e.MinHubVersion, e.MaxHubVersion);
                return new
                {
                    id = e.Id, name = e.Name, version = e.Version, url = e.Url, sha256 = e.Sha256,
                    category = e.Category, author = e.Author, description = e.Description,
                    minHubVersion = e.MinHubVersion, maxHubVersion = e.MaxHubVersion, compatible,
                    favorite = favorites.Contains(e.Id), installedVersion = current,
                    updateAvailable = compatible && current != null && Version.Parse(e.Version) > Version.Parse(current)
                };
            }).ToArray();
            return new { source = _source, hubVersion = HubCompatibility.Current.ToString(), items, warnings = _warnings };
        }
        finally { _gate.Release(); }
    }

    private static Uri Https(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException("请使用本地绝对目录或无凭据的 HTTPS 地址。");
        return uri;
    }

    private async Task Download(Uri url, Stream output, int limit, CancellationToken token)
    {
        using var client = clients.CreateClient("PluginRepository");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri is { } actual && actual != url)
            throw new InvalidDataException("仓库不接受重定向。");
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("仓库文件过大。");
        await using var data = await response.Content.ReadAsStreamAsync(timeout.Token);
        var buffer = new byte[81920];
        int count;
        while ((count = await data.ReadAsync(buffer, timeout.Token)) > 0)
        {
            if ((limit -= count) < 0) throw new InvalidDataException("仓库文件过大。");
            await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
        }
    }

    private async Task<List<Entry>> Remote(Uri source, CancellationToken token)
    {
        using var data = new MemoryStream();
        await Download(source, data, 2 * 1024 * 1024, token);
        var entries = JsonSerializer.Deserialize<Index>(data.ToArray(), Json)?.Plugins;
        if (entries is null || entries.Length > MaxItems) throw new InvalidDataException("无效的仓库索引或条目过多。");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Entry>();
        foreach (var e in entries)
        {
            if (e is null || !seen.Add(PluginPackage.Id(e.Id)) || string.IsNullOrWhiteSpace(e.Name) ||
                !Version.TryParse(e.Version, out _) || string.IsNullOrWhiteSpace(e.Url) ||
                e.Sha256 is not { Length: 64 } || !e.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("请检查索引中的 ID、名称、版本、下载地址和 SHA-256。");
            _ = HubCompatibility.IsSupported(e.MinHubVersion, e.MaxHubVersion);
            var url = Https(new Uri(source, e.Url).AbsoluteUri);
            result.Add(e with { Url = url.AbsoluteUri, Sha256 = e.Sha256.ToLowerInvariant() });
        }
        return result;
    }

    private static List<Entry> Local(string source, List<string> warnings, CancellationToken token)
    {
        PluginPackage.CheckLink(source);
        var result = new List<Entry>();
        foreach (var path in Directory.EnumerateFileSystemEntries(source))
        {
            token.ThrowIfCancellationRequested();
            if (!Directory.Exists(path) && Path.GetExtension(path).ToLowerInvariant() is not (".zip" or ".toolhub")) continue;
            if (result.Count + warnings.Count >= MaxItems) throw new InvalidDataException("仓库条目过多。");
            try
            {
                PluginPackage.CheckLink(path);
                if (Directory.Exists(path) && !File.Exists(Path.Combine(path, "plugin.json")) &&
                    !File.Exists(Path.Combine(path, "manifest.json"))) continue;
                using var stage = new Stage();
                PluginPackage.Stage(path, stage.Path);
                var m = PluginPackage.Read(stage.Path, Json);
                result.Add(new Entry(m.Id, m.Name, m.Version, path, Digest(stage.Path, token), m.Category,
                    m.Author, m.Description, m.MinHubVersion, m.MaxHubVersion));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or UnauthorizedAccessException)
            {
                warnings.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        return result.OrderBy(e => e.Id).ThenByDescending(e => Version.Parse(e.Version)).ToList();
    }

    private sealed class Stage : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("toolhub-repository-").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }

    // Frame each relative name and fixed-size content digest so file boundaries are unambiguous.
    private static string Digest(string path, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in PluginPackage.Files(path).Order(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(path, file).Replace('\\', '/') + '\0'));
            using var stream = File.OpenRead(file);
            hash.AppendData(SHA256.HashData(stream));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private async Task<object> Install(Entry item, CancellationToken token)
    {
        using var stage = new Stage();
        var local = Path.IsPathFullyQualified(_source);
        if (local)
        {
            PluginPackage.CheckLink(_source);
            PluginPackage.Stage(item.Url, stage.Path);
            if (Digest(stage.Path, token) != item.Sha256) throw new InvalidDataException("本地包已变化，请刷新仓库。");
        }
        else
        {
            using var download = new Stage();
            var archive = Path.Combine(download.Path, "package.toolhub");
            await using (var file = File.Create(archive))
            {
                await Download(Https(item.Url), file, 260 * 1024 * 1024, token);
                file.Position = 0;
                if (Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token)) != item.Sha256)
                    throw new InvalidDataException("下载包 SHA-256 校验失败。");
            }
            PluginPackage.Stage(archive, stage.Path);
        }
        var manifest = PluginPackage.Read(stage.Path, Json);
        if (manifest.Id != item.Id || manifest.Version != item.Version || manifest.Name != item.Name)
            throw new InvalidDataException("插件清单与索引中的 ID、名称或版本不一致。");
        token.ThrowIfCancellationRequested();
        return plugins.Handle("install", JsonSerializer.SerializeToElement(new { id = item.Id, path = stage.Path, confirm = true }));
    }
}
