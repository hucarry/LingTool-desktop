using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ToolHub.App.Models;
using ToolHub.App.Utils;

namespace ToolHub.App;

/// <summary>
/// Persistent registry store. SQLite is the source of truth; the legacy JSON
/// file is retained as an import/export compatibility mirror for older builds
/// and diagnostics.
/// </summary>
internal sealed partial class ToolRegistryFileStore
{
    internal const int CurrentSchemaVersion = 1;

    private readonly string _toolsFilePath;
    private readonly string _databaseFilePath;
    private readonly string _backupFilePath;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ILogger _logger;

    internal ToolRegistryFileStore(
        string toolsFilePath,
        JsonSerializerOptions jsonOptions,
        ILogger? logger = null)
    {
        _toolsFilePath = Path.GetFullPath(toolsFilePath);
        _databaseFilePath = Path.ChangeExtension(_toolsFilePath, ".db");
        if (string.Equals(_databaseFilePath, _toolsFilePath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The JSON mirror and database must have distinct paths.", nameof(toolsFilePath));
        _backupFilePath = $"{_toolsFilePath}.bak";
        _jsonOptions = jsonOptions;
        _logger = logger ?? NullLogger.Instance;
    }

    internal string GetBaseDirectory() => Path.GetDirectoryName(_toolsFilePath)!;
    internal string DatabaseFilePath => _databaseFilePath;

    internal void EnsureExists() => Read();
    internal ToolRegistryFile Read() => Execute(null);

    internal void Save(ToolRegistryFile file)
    {
        ApplyMigrations(file);
        Replace(file);
    }

    private ToolRegistryFile Replace(ToolRegistryFile file) => Execute((transaction, current) =>
    {
        var desired = file.Tools.ToDictionary(tool => tool.Id?.Trim() ?? "", StringComparer.OrdinalIgnoreCase);
        // rowid defines display order. Keep the longest desired prefix already in order.
        var retained = 0;
        foreach (var previous in current.Tools)
        {
            var id = previous.Id.Trim();
            if (retained < file.Tools.Count && desired.TryGetValue(id, out var next)
                && ReferenceEquals(next, file.Tools[retained]))
            {
                if (SerializeValue(previous) != SerializeValue(next)) Persist(transaction, next, previous.Id);
                retained++;
            }
            else Delete(transaction, previous.Id);
        }
        foreach (var tool in file.Tools.Skip(retained)) Persist(transaction, tool);
    });

    internal ToolRegistryFile WriteTool(ToolDefinition tool, bool update) => Execute((transaction, current) =>
    {
        var previous = current.Tools.SingleOrDefault(item =>
            string.Equals(item.Id.Trim(), tool.Id, StringComparison.OrdinalIgnoreCase));
        if (update && previous == null)
            throw new InvalidOperationException(ToolErrorMessages.ToolIdNotFound(tool.Id));
        if (!update && previous != null)
            throw new InvalidOperationException(ToolErrorMessages.ToolIdAlreadyExists(tool.Id));
        Persist(transaction, tool, previous?.Id);
    });

    internal (ToolRegistryFile, int) DeleteTools(HashSet<string> ids)
    {
        var count = 0;
        var snapshot = Execute((transaction, current) =>
        {
            foreach (var tool in current.Tools)
            {
                if (!ids.Contains(tool.Id.Trim())) continue;
                Delete(transaction, tool.Id);
                count++;
            }
        });
        return (snapshot, count);
    }

    private static void Delete(SqliteTransaction transaction, string id)
    {
        using var command = Command(transaction, "DELETE FROM tools WHERE id = $id;");
        command.Parameters.AddWithValue("$id", id);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("Tool deletion failed.");
    }

    private void Persist(SqliteTransaction transaction, ToolDefinition tool, string? previousId = null)
    {
        using var command = Command(transaction, previousId == null ? """
            INSERT INTO tools (id, name, type, path, runtime_path, python, cwd, args_template, args_spec, tags, description)
            VALUES ($id, $name, $type, $path, $runtimePath, $python, $cwd, $argsTemplate, $argsSpec, $tags, $description);
            """ : """
            UPDATE tools SET id=$id, name=$name, type=$type, path=$path, runtime_path=$runtimePath,
                python=$python, cwd=$cwd, args_template=$argsTemplate, args_spec=$argsSpec, tags=$tags,
                description=$description WHERE id=$previousId;
            """);
        if (previousId != null) command.Parameters.AddWithValue("$previousId", previousId);
        command.Parameters.AddWithValue("$id", tool.Id ?? string.Empty);
        command.Parameters.AddWithValue("$name", tool.Name ?? string.Empty);
        command.Parameters.AddWithValue("$type", tool.Type ?? string.Empty);
        command.Parameters.AddWithValue("$path", tool.Path ?? string.Empty);
        command.Parameters.AddWithValue("$runtimePath", (object?)tool.RuntimePath ?? DBNull.Value);
        command.Parameters.AddWithValue("$python", (object?)tool.Python ?? DBNull.Value);
        command.Parameters.AddWithValue("$cwd", (object?)tool.Cwd ?? DBNull.Value);
        command.Parameters.AddWithValue("$argsTemplate", tool.ArgsTemplate ?? string.Empty);
        command.Parameters.AddWithValue("$argsSpec", (object?)SerializeValue(tool.ArgsSpec) ?? DBNull.Value);
        command.Parameters.AddWithValue("$tags", (object?)SerializeValue(tool.Tags) ?? DBNull.Value);
        command.Parameters.AddWithValue("$description", (object?)tool.Description ?? DBNull.Value);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("Tool write failed.");
    }

    private ToolRegistryFile ReadDatabase(SqliteTransaction transaction)
    {
        var file = new ToolRegistryFile { SchemaVersion = CurrentSchemaVersion };
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id, name, type, path, runtime_path, python, cwd, args_template, args_spec, tags, description FROM tools ORDER BY rowid;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            file.Tools.Add(new ToolDefinition
            {
                Id = reader.GetString(0),
                Name = reader.GetString(1),
                Type = reader.GetString(2),
                Path = reader.GetString(3),
                RuntimePath = ReadNullableString(reader, 4),
                Python = ReadNullableString(reader, 5),
                Cwd = ReadNullableString(reader, 6),
                ArgsTemplate = reader.GetString(7),
                ArgsSpec = DeserializeValue<ArgsSpecV1>(reader, 8),
                Tags = DeserializeValue<List<string>>(reader, 9) ?? [],
                Description = ReadNullableString(reader, 10)
            });
        }

        return file;
    }

    private void SyncMirror(ToolRegistryFile snapshot)
    {
        try
        {
            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(_jsonOptions) { WriteIndented = true });
            if (File.Exists(_toolsFilePath) && File.ReadAllText(_toolsFilePath) == json) return;
            AtomicFileWriter.WriteAllText(_toolsFilePath, json, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            _logger.LogWarning(ex, "SQLite committed. Will retry registry mirror on next read.");
        }
    }

    private string? SerializeValue<T>(T? value) => value is null ? null : JsonSerializer.Serialize(value, _jsonOptions);

    private T? DeserializeValue<T>(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal)) return default;
        var raw = reader.GetString(ordinal);
        return string.IsNullOrWhiteSpace(raw) ? default : JsonSerializer.Deserialize<T>(raw, _jsonOptions);
    }

    private static string? ReadNullableString(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private ToolRegistryFile Deserialize(string path)
    {
        var fileContent = File.ReadAllText(path, Encoding.UTF8);
        var parsed = JsonSerializer.Deserialize<ToolRegistryFile>(fileContent, _jsonOptions)
            ?? throw new JsonException("Tool registry root cannot be null.");
        parsed.Tools = (parsed.Tools ?? []).OfType<ToolDefinition>().ToList();
        return parsed;
    }

    private static void ApplyMigrations(ToolRegistryFile file)
    {
        if (file.SchemaVersion < 0) throw new InvalidDataException("Invalid registry schema version.");
        if (file.SchemaVersion > CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Tool registry schema version {file.SchemaVersion} is newer than supported version {CurrentSchemaVersion}.");
        }

        if (file.SchemaVersion < 1)
        {
            if (ToolRegistryMapper.IsLegacyFixedPathTemplate(file)) file.Tools.Clear();
            file.SchemaVersion = 1;
        }
    }
}

internal sealed class ToolRegistryFile
{
    public int SchemaVersion { get; set; }
    public List<ToolDefinition> Tools { get; set; } = [];
}
