using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ToolHub.App;

internal sealed partial class ToolRegistryFileStore
{
    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Cache = SqliteCacheMode.Private, Pooling = false,
            DefaultTimeout = 5
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static SqliteCommand Command(SqliteTransaction transaction, string sql)
    {
        var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static void Run(SqliteTransaction transaction, string sql)
    {
        using var command = Command(transaction, sql);
        command.ExecuteNonQuery();
    }

    private ToolRegistryFile Execute(Action<SqliteTransaction, ToolRegistryFile>? change)
    {
        // Serialize mirror publication with commits from other registry instances/processes.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_databaseFilePath.ToUpperInvariant())));
        using var gate = new Mutex(false, "ToolHub.Registry." + key);
        try
        {
            if (!gate.WaitOne(TimeSpan.FromSeconds(10))) throw new TimeoutException("Registry is busy.");
        }
        catch (AbandonedMutexException) { /* SQLite recovers the interrupted transaction. */ }

        try
        {
            Directory.CreateDirectory(GetBaseDirectory());
            using var db = Open(_databaseFilePath, SqliteOpenMode.ReadWriteCreate);
            using (var check = db.BeginTransaction(deferred: true))
            {
                var version = Version(check);
                if (version == CurrentSchemaVersion && change == null)
                {
                    var result = ReadDatabase(check);
                    check.Commit();
                    SyncMirror(result);
                    return result;
                }
                check.Commit();
            }

            using var wal = db.CreateCommand();
            wal.CommandText = "PRAGMA journal_mode=WAL;";
            wal.ExecuteScalar();
            using var transaction = db.BeginTransaction();
            Migrate(transaction);
            var snapshot = ReadDatabase(transaction);
            if (change != null)
            {
                change(transaction, snapshot);
                snapshot = ReadDatabase(transaction);
            }
            transaction.Commit();
            SyncMirror(snapshot);
            return snapshot;
        }
        finally { gate.ReleaseMutex(); }
    }

    private static bool HasTable(SqliteTransaction transaction, string table)
    {
        using var query = Command(transaction, "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name;");
        query.Parameters.AddWithValue("$name", table);
        return query.ExecuteScalar() != null;
    }

    private static int Version(SqliteTransaction transaction)
    {
        if (!HasTable(transaction, "metadata")) return 0;
        using var query = Command(transaction, "SELECT value FROM metadata WHERE key='schemaVersion';");
        var raw = query.ExecuteScalar();
        if (raw == null) return 0;
        if (!int.TryParse(raw.ToString(), out var version) || version < 0)
            throw new InvalidDataException("Invalid tool registry schema version.");
        if (version > CurrentSchemaVersion)
            throw new InvalidDataException($"Tool registry schema version {version} is newer than supported version {CurrentSchemaVersion}.");
        return version;
    }

    private void Migrate(SqliteTransaction transaction)
    {
        if (Version(transaction) == CurrentSchemaVersion) return;
        var import = !HasTable(transaction, "tools");
        Run(transaction, """
            CREATE TABLE IF NOT EXISTS metadata (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS tools (
                id TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
                name TEXT NOT NULL, type TEXT NOT NULL, path TEXT NOT NULL,
                runtime_path TEXT, python TEXT, cwd TEXT, args_template TEXT NOT NULL,
                args_spec TEXT, tags TEXT, description TEXT
            );
            """);
        if (import)
        {
            var initial = LegacySource(out var backupOriginal);
            ApplyMigrations(initial);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tool in initial.Tools)
            {
                if (!ids.Add(tool.Id?.Trim() ?? "")) throw new InvalidDataException("Duplicate legacy tool id.");
                Persist(transaction, tool);
            }
            if (backupOriginal) File.Copy(_toolsFilePath, _backupFilePath);
        }
        else
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var query = Command(transaction, "PRAGMA table_info(tools);");
            using (var reader = query.ExecuteReader())
                while (reader.Read()) columns.Add(reader.GetString(1));
            foreach (var name in new[] { "runtime_path", "python", "cwd", "args_template", "args_spec", "tags", "description" })
            {
                if (columns.Contains(name)) continue;
                var type = name == "args_template" ? "TEXT NOT NULL DEFAULT ''" : "TEXT";
                Run(transaction, $"ALTER TABLE tools ADD COLUMN {name} {type};");
            }
        }
        Run(transaction, "INSERT OR REPLACE INTO metadata(key,value) VALUES ('schemaVersion','1');");
    }

    private ToolRegistryFile LegacySource(out bool backupOriginal)
    {
        backupOriginal = false;
        if (File.Exists(_toolsFilePath))
        {
            try
            {
                var file = Deserialize(_toolsFilePath);
                backupOriginal = !File.Exists(_backupFilePath);
                return file;
            }
            catch (JsonException ex) when (!File.Exists(_backupFilePath))
            {
                throw new InvalidDataException("Unreadable registry and no backup available.", ex);
            }
            catch (JsonException) { /* Fall through to legacy backup. */ }
        }
        if (File.Exists(_backupFilePath)) return Deserialize(_backupFilePath);
        var example = Path.Combine(GetBaseDirectory(), "tools.example.json");
        return File.Exists(example) ? Deserialize(example) : new ToolRegistryFile();
    }

    internal void CreateBackup(string path)
    {
        var target = Path.GetFullPath(path);
        if (File.Exists(target)) throw new IOException("Backup destination already exists.");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = target + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var source = Open(_databaseFilePath, SqliteOpenMode.ReadOnly))
            using (var destination = Open(temp, SqliteOpenMode.ReadWriteCreate))
                source.BackupDatabase(destination);
            _ = ReadBackup(temp);
            File.Move(temp, target);
        }
        finally
        {
            File.Delete(temp);
            File.Delete(temp + "-shm");
            File.Delete(temp + "-wal");
        }
    }

    internal ToolRegistryFile RestoreBackup(string path) => Replace(ReadBackup(Path.GetFullPath(path)));

    private ToolRegistryFile ReadBackup(string path)
    {
        using var db = Open(path, SqliteOpenMode.ReadOnly);
        using var transaction = db.BeginTransaction(deferred: true);
        using var check = Command(transaction, "PRAGMA integrity_check;");
        if (check.ExecuteScalar()?.ToString() != "ok" || Version(transaction) != CurrentSchemaVersion)
            throw new InvalidDataException("Invalid registry backup.");
        return ReadDatabase(transaction);
    }
}
