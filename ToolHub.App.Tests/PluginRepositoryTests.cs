using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace ToolHub.App.Tests;

public sealed class PluginRepositoryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("hub-repo-test-").FullName;
    private readonly PluginService _plugins;
    private readonly Server _server = new();
    private PluginRepositoryService _repo;
    private const string Index = "https://example.test/repo/index.json";
    private string Source => Path.Combine(_root, "catalog");
    private string Folder => Path.Combine(Source, "demo");

    public PluginRepositoryTests()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        _plugins = new PluginService(_root, new ToolRegistry(Path.Combine(_root, "tools.json"), options), options);
        _repo = new(_root, _plugins, _server);
        WritePackage("1.0");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private void WritePackage(string version, string? minHubVersion = null)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "main.py"), version);
        File.WriteAllText(Path.Combine(Folder, "plugin.json"), JsonSerializer.Serialize(new
        {
            id = "demo", name = "Demo", version, minHubVersion, category = "Data",
            runtime = new { type = "python", entry = "main.py" }
        }));
    }

    private async Task<JsonElement> Call(string action, object? input = null) => JsonSerializer.SerializeToElement(
        await _repo.HandleAsync(action, JsonSerializer.SerializeToElement(input), default));
    private async Task<JsonElement> First(string source) => (await Call("refresh", new { source })).GetProperty("items")[0];
    private Task<JsonElement> Install(JsonElement entry, bool confirm = true) => Call("install", new
    {
        id = entry.GetProperty("id"), version = entry.GetProperty("version"), url = entry.GetProperty("url"),
        sha256 = entry.GetProperty("sha256"), confirm
    });

    [Fact]
    public async Task LocalChangesRequireNewConfirmationAndUpdatesStayManual()
    {
        File.WriteAllText(Path.Combine(Source, "broken.zip"), "bad");
        var item = await First(Source);
        Assert.Equal(1, (await Call("list")).GetProperty("warnings").GetArrayLength());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Install(item, false));
        File.WriteAllText(Path.Combine(Folder, "main.py"), "changed");
        await Assert.ThrowsAsync<InvalidDataException>(() => Install(item));
        Assert.Null(_plugins.GetRoot("demo"));
        await Install(await First(Source));
        WritePackage("2.0");
        var update = (await Call("checkUpdates")).GetProperty("items")[0];
        Assert.True(update.GetProperty("updateAvailable").GetBoolean());
        Assert.Equal("1.0", update.GetProperty("installedVersion").GetString());
        Assert.True((await Install(update)).GetProperty("canRollback").GetBoolean());
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task ArchivesFavoritesAndUnsupportedVersions()
    {
        WritePackage("1.0", "999.0");
        ZipFile.CreateFromDirectory(Folder, Path.Combine(Source, "a.toolhub"));
        Directory.Delete(Folder, true);
        var item = await First(Source);
        Assert.False(item.GetProperty("compatible").GetBoolean());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Install(item));
        await Call("favorite", new { id = "demo", favorite = true });
        _repo = new(_root, _plugins, _server);
        Assert.True((await First(Source)).GetProperty("favorite").GetBoolean());
        Assert.Null(_plugins.GetRoot("demo"));
    }

    private void Publish(string? hash = null, string version = "1.0", string url = "demo.zip", string? maxHubVersion = null)
    {
        using var stream = new MemoryStream();
        ZipFile.CreateFromDirectory(Folder, stream);
        _server.Package = stream.ToArray();
        var sha256 = hash ?? Convert.ToHexString(SHA256.HashData(_server.Package));
        _server.Body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            plugins = new[] { new { id = "demo", name = "Demo", version, url, sha256, maxHubVersion } }
        });
    }

    [Fact]
    public async Task RemoteOnlyFetchesArchiveAfterConfirmation()
    {
        Publish();
        var item = await First(Index);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Install(item, false));
        await Call("list");
        Assert.Single(_server.Requests);
        await Install(item);
        Assert.Equal("https://example.test/repo/demo.zip", _server.Requests.Last());
        Assert.NotNull(_plugins.GetRoot("demo"));
    }

    [Fact]
    public async Task RejectBadDigestManifestMismatchAndIncompatibleManifest()
    {
        Publish(new string('a', 64));
        var item = await First(Index);
        await Assert.ThrowsAsync<InvalidDataException>(() => Install(item));
        Publish(version: "2.0");
        var other = await First(Index);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Install(item));
        await Assert.ThrowsAsync<InvalidDataException>(() => Install(other));
        WritePackage("1.0", "999.0");
        Publish();
        var incompatible = await First(Index);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Install(incompatible));
        Assert.Null(_plugins.GetRoot("demo"));
    }

    [Fact]
    public async Task RejectUnsafeSourcesRedirectsBadIndexAndCanceledRequests()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => First("http://example.test/index.json"));
        await Assert.ThrowsAsync<InvalidDataException>(() => First("https://user@example.test/index.json"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _repo.HandleAsync("refresh",
            JsonSerializer.SerializeToElement(new { source = Index }), new CancellationToken(true)));
        Assert.Empty(_server.Requests);
        Publish(url: "http://example.test/demo.zip");
        await Assert.ThrowsAsync<InvalidDataException>(() => First(Index));
        Publish(hash: "bad");
        await Assert.ThrowsAsync<InvalidDataException>(() => First(Index));
        Publish(maxHubVersion: "0.1");
        Assert.False((await First(Index)).GetProperty("compatible").GetBoolean());
        Publish(maxHubVersion: "bad");
        await Assert.ThrowsAsync<InvalidDataException>(() => First(Index));
        Assert.Single((await Call("list")).GetProperty("items").EnumerateArray());
        _server.Status = HttpStatusCode.Redirect;
        await Assert.ThrowsAsync<HttpRequestException>(() => First(Index));
    }

    private sealed class Server : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Requests { get; } = [];
        public byte[] Body = [], Package = [];
        public HttpStatusCode Status = HttpStatusCode.OK;
        public HttpClient CreateClient(string name)
        {
            Assert.Equal("PluginRepository", name);
            return new HttpClient(this, false);
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new ByteArrayContent(url == Index ? Body : Package) });
        }
    }
}
