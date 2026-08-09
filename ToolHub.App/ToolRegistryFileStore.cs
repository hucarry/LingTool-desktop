using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ToolHub.App.Models;
using ToolHub.App.Utils;

namespace ToolHub.App;

internal sealed class ToolRegistryFileStore
{
    internal const int CurrentSchemaVersion = 1;

    private readonly string _toolsFilePath;
    private readonly string _backupFilePath;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ILogger _logger;

    internal ToolRegistryFileStore(
        string toolsFilePath,
        JsonSerializerOptions jsonOptions,
        ILogger? logger = null)
    {
        _toolsFilePath = toolsFilePath;
        _backupFilePath = $"{toolsFilePath}.bak";
        _jsonOptions = jsonOptions;
        _logger = logger ?? NullLogger.Instance;
    }

    internal void EnsureExists()
    {
        if (File.Exists(_toolsFilePath))
        {
            return;
        }

        var baseDirectory = Path.GetDirectoryName(_toolsFilePath) ?? Directory.GetCurrentDirectory();
        Directory.CreateDirectory(baseDirectory);

        var exampleFilePath = Path.Combine(baseDirectory, "tools.example.json");
        if (File.Exists(exampleFilePath))
        {
            File.Copy(exampleFilePath, _toolsFilePath);
            return;
        }

        Save(new ToolRegistryFile());
    }

    internal ToolRegistryFile Read()
    {
        EnsureExists();

        ToolRegistryFile file;
        try
        {
            file = Deserialize(_toolsFilePath);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            if (!File.Exists(_backupFilePath))
            {
                throw new InvalidDataException(
                    $"Tool registry is unreadable and no backup is available: {_toolsFilePath}",
                    ex
                );
            }

            _logger.LogWarning(
                ex,
                "Tool registry is unreadable. Recovering from {BackupFilePath}.",
                _backupFilePath
            );
            file = Deserialize(_backupFilePath);
            Save(file, createBackup: false);
        }

        if (ApplyMigrations(file))
        {
            Save(file);
        }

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

        var writeOptions = new JsonSerializerOptions(_jsonOptions)
        {
            WriteIndented = true
        };
        var json = JsonSerializer.Serialize(file, writeOptions);
        AtomicFileWriter.WriteAllText(
            _toolsFilePath,
            json,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            createBackup && File.Exists(_toolsFilePath) ? _backupFilePath : null
        );
    }

    internal string GetBaseDirectory()
    {
        return Path.GetDirectoryName(_toolsFilePath) ?? Directory.GetCurrentDirectory();
    }

    internal bool Exists() => File.Exists(_toolsFilePath);

    internal DateTime GetLastWriteTimeUtc() => File.GetLastWriteTimeUtc(_toolsFilePath);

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
            throw new InvalidDataException(
                $"Tool registry schema version {file.SchemaVersion} is newer than supported version {CurrentSchemaVersion}."
            );
        }

        var changed = false;
        if (file.SchemaVersion < 1)
        {
            if (ToolRegistryMapper.IsLegacyFixedPathTemplate(file))
            {
                file.Tools.Clear();
            }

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
