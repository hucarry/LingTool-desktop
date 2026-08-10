using System.Text.Json;
using ToolHub.App;
using ToolHub.App.Models;

namespace ToolHub.App.Tests;

public sealed class ToolRegistryFileStoreTests
{
    [Fact]
    public void EnsureExists_ShouldCreateDefaultTemplate_WhenExampleDoesNotExist()
    {
        var root = Path.Combine(Path.GetTempPath(), "toolhub-filestore-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var toolsFilePath = Path.Combine(root, "tools.json");
            var store = new ToolRegistryFileStore(toolsFilePath, new JsonSerializerOptions(JsonSerializerDefaults.Web));

            store.EnsureExists();

            Assert.True(File.Exists(toolsFilePath));
            var content = File.ReadAllText(toolsFilePath);
            Assert.Contains("\"schemaVersion\": 1", content, StringComparison.Ordinal);
            Assert.Contains("\"tools\": []", content, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Read_ShouldClearLegacyFixedPathTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "toolhub-filestore-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var toolsFilePath = Path.Combine(root, "tools.json");
            var legacy = """
{
  "tools": [
    {
      "id": "demo_py",
      "name": "Demo Py",
      "type": "python",
      "path": "D:/tools/demo.py",
      "runtimePath": "D:/tools/python.exe",
      "cwd": "D:/tools"
    },
    {
      "id": "demo_exe",
      "name": "Demo Exe",
      "type": "executable",
      "path": "D:/tools/demo.exe",
      "cwd": "D:/tools"
    }
  ]
}
""";
            File.WriteAllText(toolsFilePath, legacy);

            var store = new ToolRegistryFileStore(toolsFilePath, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var parsed = store.Read();

            Assert.Empty(parsed.Tools);

            var saved = File.ReadAllText(toolsFilePath);
            Assert.Contains("\"schemaVersion\": 1", saved, StringComparison.Ordinal);
            Assert.Contains("\"tools\": []", saved, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Read_ShouldRebuildCorruptJsonMirrorFromSqlite()
    {
        var root = Path.Combine(Path.GetTempPath(), "toolhub-filestore-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var toolsFilePath = Path.Combine(root, "tools.json");
            var store = new ToolRegistryFileStore(
                toolsFilePath,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            );
            var original = new ToolRegistryFile
            {
                Tools =
                [
                    new ToolDefinition
                    {
                        Id = "original",
                        Name = "Original",
                        Type = "command",
                        Path = "cmd.exe"
                    }
                ]
            };

            store.Save(original);
            store.Save(new ToolRegistryFile());
            File.WriteAllText(toolsFilePath, "{not-json");

            var recovered = store.Read();

            Assert.Empty(recovered.Tools);
            Assert.Contains("\"schemaVersion\": 1", File.ReadAllText(toolsFilePath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Read_ShouldRejectUnsupportedFutureSchema()
    {
        var root = Path.Combine(Path.GetTempPath(), "toolhub-filestore-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var toolsFilePath = Path.Combine(root, "tools.json");
            File.WriteAllText(toolsFilePath, """{"schemaVersion":999,"tools":[]}""");
            var store = new ToolRegistryFileStore(
                toolsFilePath,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            );

            var error = Assert.Throws<InvalidDataException>(() => store.Read());

            Assert.Contains("newer than supported", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void EnsureExists_ShouldMigrateLegacyJsonToSqlite_AndCreateBackup()
    {
        var root = Path.Combine(Path.GetTempPath(), "toolhub-filestore-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var toolsFilePath = Path.Combine(root, "tools.json");
            File.WriteAllText(toolsFilePath, """
                {"schemaVersion":1,"tools":[{"id":"legacy","name":"Legacy","type":"command","path":"echo"}]}
                """);

            var store = new ToolRegistryFileStore(toolsFilePath, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            store.EnsureExists();
            var parsed = store.Read();

            Assert.True(File.Exists(Path.Combine(root, "tools.db")));
            Assert.True(File.Exists(toolsFilePath + ".bak"));
            var tool = Assert.Single(parsed.Tools);
            Assert.Equal("legacy", tool.Id);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Save_ShouldRollbackTransaction_WhenAConstraintFails()
    {
        var root = Path.Combine(Path.GetTempPath(), "toolhub-filestore-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var toolsFilePath = Path.Combine(root, "tools.json");
            var store = new ToolRegistryFileStore(toolsFilePath, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            store.Save(new ToolRegistryFile
            {
                Tools = [new ToolDefinition { Id = "baseline", Name = "Baseline", Type = "command", Path = "echo" }]
            });

            Assert.ThrowsAny<Exception>(() => store.Save(new ToolRegistryFile
            {
                Tools =
                [
                    new ToolDefinition { Id = "duplicate", Name = "First", Type = "command", Path = "echo" },
                    new ToolDefinition { Id = "DUPLICATE", Name = "Second", Type = "command", Path = "echo" }
                ]
            }));

            var persisted = store.Read();
            var tool = Assert.Single(persisted.Tools);
            Assert.Equal("baseline", tool.Id);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
