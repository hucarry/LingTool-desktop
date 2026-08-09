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

    private DateTime _lastLoadedUtc = DateTime.MinValue;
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

        _fileStore.EnsureExists();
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
            var tool = _tools.FirstOrDefault(item => string.Equals(item.Id, toolId, StringComparison.Ordinal));
            return tool is null
                ? null
                : ToolRegistryMapper.BuildToolView(tool, _fileStore.GetBaseDirectory());
        }
    }

    public ToolItem AddTool(ToolDefinition source)
    {
        lock (_syncRoot)
        {
            var candidate = ToolRegistryMapper.NormalizeDefinition(source);

            // Validate input
            var validationResult = _validator.Validate(candidate);
            if (!validationResult.IsValid)
            {
                throw new InvalidOperationException(
                    $"Tool validation failed: {validationResult}"
                );
            }

            var registryFile = _fileStore.Read();

            var duplicate = registryFile.Tools.Any(item =>
                string.Equals(item.Id?.Trim(), candidate.Id, StringComparison.OrdinalIgnoreCase)
            );
            if (duplicate)
            {
                throw new InvalidOperationException(ToolErrorMessages.ToolIdAlreadyExists(candidate.Id));
            }

            var validatedCandidate = ToolRegistryMapper.BuildToolView(candidate, _fileStore.GetBaseDirectory());
            if (!validatedCandidate.Valid)
            {
                throw new InvalidOperationException(
                    validatedCandidate.ValidationMessage ?? ToolErrorMessages.ToolConfigurationInvalid
                );
            }

            registryFile.Tools.Add(candidate);
            _fileStore.Save(registryFile);

            _tools = registryFile.Tools
                .Select(ToolRegistryMapper.NormalizeDefinition)
                .ToList();
            _lastLoadedUtc = _fileStore.GetLastWriteTimeUtc();

            return ToolRegistryMapper.CloneTool(validatedCandidate);
        }
    }

    public ToolItem UpdateTool(ToolDefinition source)
    {
        lock (_syncRoot)
        {
            var candidate = ToolRegistryMapper.NormalizeDefinition(source);

            // Validate input
            var validationResult = _validator.Validate(candidate);
            if (!validationResult.IsValid)
            {
                throw new InvalidOperationException(
                    $"Tool validation failed: {validationResult}"
                );
            }

            var registryFile = _fileStore.Read();

            var existingIndex = registryFile.Tools.FindIndex(item =>
                string.Equals(item.Id?.Trim(), candidate.Id, StringComparison.OrdinalIgnoreCase)
            );
            if (existingIndex < 0)
            {
                throw new InvalidOperationException(ToolErrorMessages.ToolIdNotFound(candidate.Id));
            }

            var validatedCandidate = ToolRegistryMapper.BuildToolView(candidate, _fileStore.GetBaseDirectory());
            if (!validatedCandidate.Valid)
            {
                throw new InvalidOperationException(
                    validatedCandidate.ValidationMessage ?? ToolErrorMessages.ToolConfigurationInvalid
                );
            }

            registryFile.Tools[existingIndex] = candidate;
            _fileStore.Save(registryFile);

            _tools = registryFile.Tools
                .Select(ToolRegistryMapper.NormalizeDefinition)
                .ToList();
            _lastLoadedUtc = _fileStore.GetLastWriteTimeUtc();

            return ToolRegistryMapper.CloneTool(validatedCandidate);
        }
    }

    public int DeleteTools(IReadOnlyCollection<string> toolIds)
    {
        lock (_syncRoot)
        {
            var normalizedIds = new HashSet<string>(
                toolIds
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => id.Trim()),
                StringComparer.OrdinalIgnoreCase
            );

            if (normalizedIds.Count == 0)
            {
                return 0;
            }

            var registryFile = _fileStore.Read();
            var before = registryFile.Tools.Count;
            registryFile.Tools = registryFile.Tools
                .Where(item => !normalizedIds.Contains((item.Id ?? string.Empty).Trim()))
                .ToList();

            var deleted = before - registryFile.Tools.Count;
            if (deleted <= 0)
            {
                return 0;
            }

            _fileStore.Save(registryFile);

            _tools = registryFile.Tools
                .Select(ToolRegistryMapper.NormalizeDefinition)
                .ToList();
            _lastLoadedUtc = _fileStore.GetLastWriteTimeUtc();

            return deleted;
        }
    }

    private void Reload(bool force = false)
    {
        var now = DateTime.UtcNow;

        lock (_syncRoot)
        {
            // Check if reload is needed before acquiring expensive I/O operations
            if (!force && (now - _lastCheckedUtc) < _options.MinReloadInterval)
            {
                return;
            }

            _lastCheckedUtc = now;

            if (!_fileStore.Exists())
            {
                _tools = new List<ToolDefinition>();
                _lastLoadedUtc = now;
                return;
            }

            var lastWriteUtc = _fileStore.GetLastWriteTimeUtc();
            if (!force && lastWriteUtc <= _lastLoadedUtc)
            {
                return;
            }

            var parsed = _fileStore.Read();
            // Replace entire list atomically to ensure thread-safe reads
            _tools = parsed.Tools
                .OfType<ToolDefinition>()
                .Select(ToolRegistryMapper.NormalizeDefinition)
                .ToList();

            _lastLoadedUtc = _fileStore.GetLastWriteTimeUtc();
        }
    }
}
