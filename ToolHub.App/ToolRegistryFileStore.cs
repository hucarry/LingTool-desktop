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
internal sealed class ToolRegistryFileStore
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
        _toolsFilePath = toolsFilePath;
        _databaseFilePath = Path.ChangeExtension(toolsFilePath, ".db");
        _backupFilePath = $"{toolsFilePath}.bak";
        _jsonOptions = jsonOptions;
        _logger = logger ?? NullLogger.Instance;
    }

    internal void EnsureExists()
    {
        var baseDirectory = Path.GetDirectoryName(_toolsFilePath) ?? Directory.GetCurrentDirectory();
        Directory.CreateDirectory(baseDirectory);

        if (File.Exists(_databaseFilePath))
        {
            InitializeDatabase();
            return;
        }

        ToolRegistryFile initial;
        if (File.Exists(_toolsFilePath))
        {
            try
            {
                initial = Deserialize(_toolsFilePath);
                ApplyMigrations(initial);
                File.Copy(_toolsFilePath, _backupFilePath, overwrite: true);
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                if (!File.Exists(_backupFilePath))
                {
                    throw new InvalidDataException(
                        $"Tool registry is unreadable and no backup is available: {_toolsFilePath}", ex);
                }

                initial = Deserialize(_backupFilePath);
                ApplyMigrations(initial);
            }
        }
        else
        {
            var exampleFilePath = Path.Combine(baseDirectory, "tools.example.json");
            initial = File.Exists(exampleFilePath)
                ? Deserialize(exampleFilePath)
                : new ToolRegistryFile();
        }

        InitializeDatabase();
        Save(initial, createBackup: false);
    }

    internal ToolRegistryFile Read()
    {
        EnsureExists();
        var file = ReadDatabase();
        RepairJsonMirrorIfNeeded(file);
        return file;
    }

    internal void Save(ToolRegistryFile file)
    {
        Save(file, createBackup: true);
    }

    private void Save(ToolRegistryFile file, bool createBackup)
    {
        file.SchemaVersion = CurrentSchemaVersion;
        file.Tools ??= [];
        InitializeDatabase();

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var clear = connection.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM tools;";
            clear.ExecuteNonQuery();
        }

        foreach (var tool in file.Tools.OfType<ToolDefinition>())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO tools
                    (id, name, type, path, runtime_path, python, cwd, args_template, args_spec, tags, description)
                VALUES
                    ($id, $name, $type, $path, $runtimePath, $python, $cwd, $argsTemplate, $argsSpec, $tags, $description);
                """;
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
            command.ExecuteNonQuery();
        }

        using (var metadata = connection.CreateCommand())
        {
            metadata.Transaction = transaction;
            metadata.CommandText = "INSERT INTO metadata(key, value) VALUES ('schemaVersion', $version) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
            metadata.Parameters.AddWithValue("$version", CurrentSchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            metadata.ExecuteNonQuery();
        }

        transaction.Commit();

        // Keep the legacy file available for import by older versions and for
        // existing diagnostics consumers. It is never read for normal queries.
        WriteJsonMirror(file, createBackup);
    }

    internal string GetBaseDirectory() => Path.GetDirectoryName(_toolsFilePath) ?? Directory.GetCurrentDirectory();

    internal bool Exists() => File.Exists(_databaseFilePath) || File.Exists(_toolsFilePath);

    internal DateTime GetLastWriteTimeUtc()
    {
        var dbTime = File.Exists(_databaseFilePath) ? File.GetLastWriteTimeUtc(_databaseFilePath) : DateTime.MinValue;
        return dbTime == DateTime.MinValue ? File.GetLastWriteTimeUtc(_toolsFilePath) : dbTime;
    }

    internal string DatabaseFilePath => _databaseFilePath;

    private ToolRegistryFile ReadDatabase()
    {
        using var connection = OpenConnection();
        var file = new ToolRegistryFile { SchemaVersion = ReadSchemaVersion(connection) };
        if (file.SchemaVersion > CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Tool registry schema version {file.SchemaVersion} is newer than supported version {CurrentSchemaVersion}.");
        }

        using var command = connection.CreateCommand();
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

        if (ApplyMigrations(file))
        {
            Save(file);
        }

        return file;
    }

    private void InitializeDatabase()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS metadata (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS tools (
                id TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
                name TEXT NOT NULL,
                type TEXT NOT NULL,
                path TEXT NOT NULL,
                runtime_path TEXT NULL,
                python TEXT NULL,
                cwd TEXT NULL,
                args_template TEXT NOT NULL,
                args_spec TEXT NULL,
                tags TEXT NULL,
                description TEXT NULL
            );
            INSERT INTO metadata(key, value) VALUES ('schemaVersion', $version)
                ON CONFLICT(key) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$version", CurrentSchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databaseFilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    private void RepairJsonMirrorIfNeeded(ToolRegistryFile file)
    {
        try
        {
            if (File.Exists(_toolsFilePath))
            {
                _ = Deserialize(_toolsFilePath);
                return;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _logger.LogWarning(
                ex,
                "Tool registry JSON mirror is unreadable. Rebuilding it from SQLite."
            );
        }

        WriteJsonMirror(file, createBackup: false);
    }

    private void WriteJsonMirror(ToolRegistryFile file, bool createBackup)
    {
        var writeOptions = new JsonSerializerOptions(_jsonOptions) { WriteIndented = true };
        var json = JsonSerializer.Serialize(file, writeOptions);
        AtomicFileWriter.WriteAllText(
            _toolsFilePath,
            json,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            createBackup && File.Exists(_toolsFilePath) ? _backupFilePath : null
        );
    }

    private int ReadSchemaVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM metadata WHERE key = 'schemaVersion' LIMIT 1;";
        var value = command.ExecuteScalar()?.ToString();
        return int.TryParse(value, out var version) ? version : 0;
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

    private static bool ApplyMigrations(ToolRegistryFile file)
    {
        if (file.SchemaVersion > CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Tool registry schema version {file.SchemaVersion} is newer than supported version {CurrentSchemaVersion}.");
        }

        var changed = false;
        if (file.SchemaVersion < 1)
        {
            if (ToolRegistryMapper.IsLegacyFixedPathTemplate(file)) file.Tools.Clear();
            file.SchemaVersion = 1;
            changed = true;
        }

        return changed;
    }
}

internal sealed class ToolRegistryFile
{
    public int SchemaVersion { get; set; }
    public List<ToolDefinition> Tools { get; set; } = [];
}
