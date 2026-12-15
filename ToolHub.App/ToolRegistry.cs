using System.Text.Json;
using ToolHub.App.Configuration;
using ToolHub.App.Models;
using ToolHub.App.Validation;

namespace ToolHub.App;

public sealed class ToolRegistry : IToolRegistry
{
    private readonly ToolRegistryOptions _options;
    private readonly ToolRegistryFileStore _fileStore;
    private readonly IValidator<ToolDefinition> _validator;
    private readonly object _syncRoot = new();

    private DateTime _lastCheckedUtc = DateTime.MinValue;
    private List<ToolDefinition> _tools = new();

    public ToolRegistry(string toolsFilePath, JsonSerializerOptions jsonOptions)
        : this(toolsFilePath, jsonOptions, new ToolRegistryOptions(), new ToolDefinitionValidator())
    {
    }

    public ToolRegistry(
        string toolsFilePath,
        JsonSerializerOptions jsonOptions,
        ToolRegistryOptions options,
        IValidator<ToolDefinition> validator)
    {
        _options = options;
        _validator = validator;
        _fileStore = new ToolRegistryFileStore(toolsFilePath, jsonOptions);

        Reload(force: true);
    }

    public IReadOnlyList<ToolItem> GetTools()
    {
        Reload();

        lock (_syncRoot)
        {
            var baseDirectory = _fileStore.GetBaseDirectory();
            // Create defensive copy to prevent modification of internal list
            return _tools
                .Select(tool => ToolRegistryMapper.BuildToolView(tool, baseDirectory))
                .ToList();
        }
    }

    public ToolItem? GetToolById(string toolId)
    {
        Reload();

        lock (_syncRoot)
        {
            var tool = _tools.FirstOrDefault(item => string.Equals(item.Id, toolId, StringComparison.OrdinalIgnoreCase));
            return tool is null
                ? null
                : ToolRegistryMapper.BuildToolView(tool, _fileStore.GetBaseDirectory());
        }
    }

    public ToolItem AddTool(ToolDefinition source) => WriteTool(source, update: false);

    public ToolItem UpdateTool(ToolDefinition source) => WriteTool(source, update: true);

    private ToolItem WriteTool(ToolDefinition source, bool update)
    {
        lock (_syncRoot)
        {
            var candidate = ToolRegistryMapper.NormalizeDefinition(source);
            var result = _validator.Validate(candidate);
            if (!result.IsValid)
                throw new InvalidOperationException($"Tool validation failed: {result}");

            var view = ToolRegistryMapper.BuildToolView(candidate, _fileStore.GetBaseDirectory());
            if (!view.Valid)
                throw new InvalidOperationException(view.ValidationMessage ?? ToolErrorMessages.ToolConfigurationInvalid);

            SetSnapshot(_fileStore.WriteTool(candidate, update));
            return ToolRegistryMapper.CloneTool(view);
        }
    }

    public int DeleteTools(IReadOnlyCollection<string> toolIds)
    {
        var ids = toolIds.Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (ids.Count == 0) return 0;

        lock (_syncRoot)
        {
            var (snapshot, count) = _fileStore.DeleteTools(ids);
            SetSnapshot(snapshot);
            return count;
        }
    }

    public void CreateBackup(string path) => _fileStore.CreateBackup(path);

    public void RestoreBackup(string path)
    {
        lock (_syncRoot)
        {
            SetSnapshot(_fileStore.RestoreBackup(path));
        }
    }

    private void Reload(bool force = false)
    {
        lock (_syncRoot)
        {
            if (!force && DateTime.UtcNow - _lastCheckedUtc < _options.MinReloadInterval) return;
            // A committed WAL transaction need not change the main file timestamp.
            SetSnapshot(_fileStore.Read());
        }
    }

    private void SetSnapshot(ToolRegistryFile file)
    {
        _tools = file.Tools.Select(ToolRegistryMapper.NormalizeDefinition).ToList();
        _lastCheckedUtc = DateTime.UtcNow;
    }
}
