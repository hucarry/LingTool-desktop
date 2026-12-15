using System.Text.Json;
using Microsoft.Data.Sqlite;
using ToolHub.App.Configuration;
using ToolHub.App.Models;
using ToolHub.App.Validation;

namespace ToolHub.App.Tests;

public sealed class ToolRegistrySqliteTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("toolhub-registry-");
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private string Mirror => Path.Combine(_root.FullName, "tools.json");
    private string Database => Path.ChangeExtension(Mirror, ".db");
    private string Backup => Path.Combine(_root.FullName, "snapshot.db");
    private ToolRegistry Registry() => new(Mirror, _json,
        new ToolRegistryOptions { MinReloadInterval = TimeSpan.Zero }, new ToolDefinitionValidator());
    private static ToolDefinition Tool(string id) => new()
    {
        Id = id, Name = id, Type = "url", Path = "https://example.org/"
    };

    private SqliteConnection Open(string? path = null)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path ?? Database, Pooling = false }.ToString());
        db.Open();
        return db;
    }

    private static object? Sql(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void MutationsOnlyTouchTargetRowsAndPreserveOrder()
    {
        var registry = Registry();
        registry.AddTool(Tool("keep"));
        using var db = Open();
        Sql(db, """
            CREATE TABLE audit(entry TEXT);
            CREATE TRIGGER ins AFTER INSERT ON tools BEGIN INSERT INTO audit VALUES ('+'||NEW.id); END;
            CREATE TRIGGER upd AFTER UPDATE ON tools BEGIN INSERT INTO audit VALUES ('='||NEW.id); END;
            CREATE TRIGGER del AFTER DELETE ON tools BEGIN INSERT INTO audit VALUES ('-'||OLD.id); END;
            """);
        registry.AddTool(Tool("one"));
        registry.AddTool(Tool("two"));
        registry.UpdateTool(Tool("ONE"));
        Assert.Throws<InvalidOperationException>(() => registry.AddTool(Tool("one")));
        Assert.Throws<InvalidOperationException>(() => registry.UpdateTool(Tool("missing")));
        Assert.Equal(1, registry.DeleteTools([" TWO ", "two", "missing"]));
        Assert.Equal(0, registry.DeleteTools(["absent"]));
        Assert.Equal("+one,+two,=ONE,-two", Sql(db, "SELECT group_concat(entry) FROM audit;"));
        Assert.Equal(["keep", "ONE"], registry.GetTools().Select(t => t.Id));
    }

    [Fact]
    public async Task ConcurrentInstancesKeepBothWritesAndPublishLatestMirror()
    {
        var a = Registry();
        var b = Registry();
        await Task.WhenAll(Task.Run(() => a.AddTool(Tool("a"))), Task.Run(() => b.AddTool(Tool("b"))));
        var file = JsonSerializer.Deserialize<ToolRegistryFile>(File.ReadAllText(Mirror), _json)!;
        Assert.Equal(["a", "b"], file.Tools.Select(t => t.Id).Order());
        Assert.Equal(2, a.GetTools().Count);
        Assert.Equal(2, b.GetTools().Count);
    }

    [Fact]
    public void FailedBatchRollsBackRowsAndMirror()
    {
        var registry = Registry();
        registry.AddTool(Tool("a"));
        registry.AddTool(Tool("b"));
        var before = File.ReadAllText(Mirror);
        using var db = Open();
        Sql(db, "CREATE TRIGGER veto BEFORE DELETE ON tools WHEN OLD.id='b' BEGIN SELECT RAISE(ABORT,'no'); END;");
        Assert.Throws<SqliteException>(() => registry.DeleteTools(["a", "b"]));
        Assert.Equal(before, File.ReadAllText(Mirror));
        Assert.Equal(2, registry.GetTools().Count);
    }

    [Fact]
    public void MirrorFailureDoesNotUndoCommitAndValidStaleMirrorIsRepaired()
    {
        var registry = Registry();
        File.Delete(Mirror);
        Directory.CreateDirectory(Mirror);
        registry.AddTool(Tool("saved"));
        Directory.Delete(Mirror);
        File.WriteAllText(Mirror, """{"tools":[]}""");
        Assert.Single(registry.GetTools());
        Assert.Contains("saved", File.ReadAllText(Mirror));
    }

    [Fact]
    public void WalChangesAreVisibleAndRestoreKeepsLiveHistory()
    {
        var registry = Registry();
        registry.AddTool(Tool("a"));
        using var db = Open();
        Sql(db, "PRAGMA wal_autocheckpoint=0;");
        Sql(db, "CREATE TABLE run_history(id INTEGER); UPDATE tools SET name='wal';");
        Assert.Equal("wal", registry.GetToolById("a")!.Name);
        registry.CreateBackup(Backup);
        registry.DeleteTools(["a"]);
        Sql(db, "INSERT INTO run_history VALUES (42);");
        registry.RestoreBackup(Backup);
        Assert.Equal(42L, Sql(db, "SELECT id FROM run_history;"));
        Assert.Equal("wal", registry.GetToolById("a")!.Name);
        Assert.Throws<IOException>(() => registry.CreateBackup(Backup));
    }

    [Theory]
    [InlineData("999")]
    [InlineData("broken")]
    [InlineData("-1")]
    public void InvalidVersionRejectsReadsWritesAndRestore(string version)
    {
        var registry = Registry();
        registry.AddTool(Tool("live"));
        registry.CreateBackup(Backup);
        using (var snapshot = Open(Backup))
            Sql(snapshot, $"UPDATE metadata SET value='{version}' WHERE key='schemaVersion';");
        Assert.Throws<InvalidDataException>(() => registry.RestoreBackup(Backup));
        using var db = Open();
        Sql(db, $"UPDATE metadata SET value='{version}' WHERE key='schemaVersion';");
        Assert.Throws<InvalidDataException>(() => registry.GetTools());
        Assert.Throws<InvalidDataException>(() => registry.DeleteTools(["live"]));
        Assert.Equal("live", Sql(db, "SELECT id FROM tools;"));
        Assert.Equal(version, Sql(db, "SELECT value FROM metadata WHERE key='schemaVersion';"));
    }

    [Fact]
    public void LegacyTableMigratesOnceWithoutImportingStaleJson()
    {
        using var db = Open();
        Sql(db, """
            CREATE TABLE tools(id TEXT PRIMARY KEY, name TEXT, type TEXT, path TEXT);
            INSERT INTO tools VALUES('old','legacy','url','https://example.org');
            """);
        File.WriteAllText(Mirror, """{"tools":[]}""");
        Assert.Single(Registry().GetTools());
        Assert.Equal("old", Assert.Single(Registry().GetTools()).Id);
        Assert.Equal("1", Sql(db, "SELECT value FROM metadata WHERE key='schemaVersion';"));
    }

    [Fact]
    public void FailedImportCanBeRetriedAndLegacyBackupSurvivesWrites()
    {
        File.WriteAllText(Mirror, """{"tools":[{"id":"a"},{"id":"A"}]}""");
        Assert.Throws<InvalidDataException>(() => Registry());
        File.WriteAllText(Mirror, """{"tools":[{"id":"fixed"}]}""");
        var registry = Registry();
        Assert.Equal("fixed", Assert.Single(registry.GetTools()).Id);
        var original = File.ReadAllText(Mirror + ".bak");
        Assert.Contains("fixed", original);
        registry.AddTool(Tool("next"));
        Assert.Equal(original, File.ReadAllText(Mirror + ".bak"));
    }

    [Fact]
    public void CorruptDatabaseNeverFallsBackToJson()
    {
        File.WriteAllText(Database, "invalid database");
        File.WriteAllText(Mirror, "{}");
        Assert.Throws<SqliteException>(() => Registry());
        Assert.Equal("invalid database", File.ReadAllText(Database));
        Assert.Equal("{}", File.ReadAllText(Mirror));
    }

    [Fact]
    public void CorruptBackupLeavesLiveToolsUntouched()
    {
        var registry = Registry();
        registry.AddTool(Tool("keep"));
        File.WriteAllText(Backup, "invalid backup");
        Assert.Throws<SqliteException>(() => registry.RestoreBackup(Backup));
        Assert.Equal("keep", Assert.Single(registry.GetTools()).Id);
    }

    [Fact]
    public void RestoreReinstatesOriginalOrder()
    {
        var registry = Registry();
        registry.AddTool(Tool("first"));
        registry.AddTool(Tool("second"));
        registry.CreateBackup(Backup);
        registry.DeleteTools(["first"]);
        registry.RestoreBackup(Backup);
        Assert.Equal(["first", "second"], registry.GetTools().Select(t => t.Id));
    }

    [Fact]
    public void BrokenLegacyJsonCanUseBackupBeforeFirstImport()
    {
        File.WriteAllText(Mirror, "{");
        File.WriteAllText(Mirror + ".bak", """{"tools":[{"id":"legacy"}]}""");
        var registry = Registry();
        Assert.Equal("legacy", Assert.Single(registry.GetTools()).Id);
        registry.DeleteTools(["legacy"]);
        File.WriteAllText(Mirror, "{");
        Assert.Empty(Registry().GetTools());
    }
}
