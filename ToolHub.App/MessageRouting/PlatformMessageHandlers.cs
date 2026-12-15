using System.Text.Json;
using ToolHub.App.Models;

namespace ToolHub.App;

internal delegate Task<object> PlatformAction(string action, JsonElement input, CancellationToken token);

internal sealed class PlatformMessageHandlers(
    BackgroundTaskSupervisor tasks,
    IReadOnlyDictionary<string, PlatformAction> features) : IMessageRouteRegistrar, IDisposable
{
    private readonly Lazy<DirectoryInfo> staging = new(() => Directory.CreateTempSubdirectory("ToolHub-"));
    private readonly object stagingLock = new();
    private readonly List<string> stagedFiles = [];
    private sealed record Request(string Domain, string Action, JsonElement Input);

    public void Register(IDictionary<string, MessageHandler> handlers) =>
        handlers.Add(BridgeMessageTypes.PlatformRequest, Dispatch);

    private void Dispatch(MessageContext context, string json)
    {
        void Reply(object? result) => context.SendMessage(new { type = BridgeMessageTypes.PlatformResult, result });
        void Fail(Exception ex) => context.SendMessage(new { type = BridgeMessageTypes.PlatformResult, error = ex.Message });
        try
        {
            var request = JsonSerializer.Deserialize<Request>(json, context.JsonOptions);
            if (request is null || string.IsNullOrWhiteSpace(request.Action) || request.Input.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid platform request.");
            if (request.Domain == "dialog" && request.Action is "open" or "save")
            {
                Reply(context.BrowseFile(null, "*.toolhub", request.Action == "save" ? "exportPlugin" : "importPlugin") ?? "");
                return;
            }
            if (!tasks.TryRun($"platform:{request.Domain}:{request.Action}", async token =>
            {
                if (request.Domain == "dialog" && request.Action == "stage")
                    Reply(Stage(request.Input));
                else if (features.TryGetValue(request.Domain, out var run))
                    Reply(await run(request.Action, request.Input, token).ConfigureAwait(false));
                else
                    throw new InvalidDataException("Unknown platform domain.");
            }, Fail)) throw new InvalidOperationException("Application is closing.");
        }
        catch (Exception ex) { Fail(ex); }
    }

    private string Stage(JsonElement input)
    {
        var data = input.GetProperty("base64").GetString();
        if (string.IsNullOrEmpty(data) || data.Length > 48 * 1024 * 1024)
            throw new InvalidDataException("For packages over 36 MiB use the file picker.");
        lock (stagingLock)
        {
            if (stagedFiles.Count >= 8)
            {
                File.Delete(stagedFiles[0]);
                stagedFiles.RemoveAt(0);
            }
            var path = Path.Combine(staging.Value.FullName, $"{Guid.NewGuid():N}.toolhub");
            var bytes = Convert.FromBase64String(data);
            stagedFiles.Add(path);
            File.WriteAllBytes(path, bytes);
            return path;
        }
    }

    public void Dispose()
    {
        lock (stagingLock)
        {
            if (!staging.IsValueCreated) return;
            try
            {
                foreach (var path in stagedFiles) File.Delete(path);
                staging.Value.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Warning(e, "Could not clean up staged packages");
            }
        }
    }
}
