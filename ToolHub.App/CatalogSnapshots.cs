using System.Text.Json;

namespace ToolHub.App;

internal sealed class CatalogSnapshots(string root, ToolRegistry registry)
{
    private readonly string folder = Path.Combine(root, "backups");
    private readonly object gate = new();

    public Task<object> HandleAsync(string action, JsonElement input, CancellationToken token)
    {
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(folder);
            string[] List() => Directory.GetFiles(folder, "catalog-*.db").Select(Path.GetFileName)
                .OfType<string>().OrderDescending(StringComparer.Ordinal).ToArray();
            void Backup() => registry.CreateBackup(Path.Combine(folder,
                $"catalog-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.db"));
            switch (action)
            {
                case "list": break;
                case "create": Backup(); break;
                case "restore":
                    var file = input.GetProperty("file").GetString();
                    if (!input.GetProperty("confirm").GetBoolean() || file is null || !List().Contains(file))
                        throw new InvalidOperationException("Select a backup and confirm restoration.");
                    Backup();
                    registry.RestoreBackup(Path.Combine(folder, file));
                    break;
                default: throw new InvalidDataException("Unknown backup operation.");
            }
            return Task.FromResult<object>(List());
        }
    }
}
