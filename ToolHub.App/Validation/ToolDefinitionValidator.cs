using ToolHub.App.Models;

namespace ToolHub.App.Validation;

/// <summary>
/// Validator for ToolDefinition objects.
/// </summary>
public sealed class ToolDefinitionValidator : IValidator<ToolDefinition>
{
    private const int MaxIdLength = 100;
    private const int MaxNameLength = 200;
    private const int MaxPathLength = 2000;
    private const int MaxDescriptionLength = 1000;

    private static readonly HashSet<string> ValidToolTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ToolTypes.Python,
        ToolTypes.Node,
        ToolTypes.Command,
        ToolTypes.Executable,
        ToolTypes.Url
    };

    public ValidationResult Validate(ToolDefinition tool)
    {
        var result = new ValidationResult();

        if (tool == null)
        {
            result.AddError("Tool definition cannot be null.");
            return result;
        }

        ValidateId(tool, result);
        ValidateName(tool, result);
        ValidateType(tool, result);
        ValidatePath(tool, result);
        ValidateRuntimePath(tool, result);
        ValidateCwd(tool, result);
        ValidateDescription(tool, result);

        return result;
    }

    private static void ValidateId(ToolDefinition tool, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(tool.Id))
        {
            result.AddError("Tool ID is required.");
            return;
        }

        if (tool.Id.Length > MaxIdLength)
        {
            result.AddError($"Tool ID must be less than {MaxIdLength} characters.");
        }

        // Check for invalid characters
        if (tool.Id.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
        {
            result.AddError("Tool ID contains invalid characters.");
        }

        // Check for control characters
        if (tool.Id.Any(char.IsControl))
        {
            result.AddError("Tool ID contains control characters.");
        }
    }

    private static void ValidateName(ToolDefinition tool, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(tool.Name))
        {
            result.AddError("Tool name is required.");
            return;
        }

        if (tool.Name.Length > MaxNameLength)
        {
            result.AddError($"Tool name must be less than {MaxNameLength} characters.");
        }

        if (tool.Name.Any(char.IsControl))
        {
            result.AddError("Tool name contains control characters.");
        }
    }

    private static void ValidateType(ToolDefinition tool, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(tool.Type))
        {
            result.AddError("Tool type is required.");
            return;
        }

        if (!ValidToolTypes.Contains(tool.Type))
        {
            result.AddError($"Tool type '{tool.Type}' is not valid. Must be one of: {string.Join(", ", ValidToolTypes)}.");
        }
    }

    private static void ValidatePath(ToolDefinition tool, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(tool.Path))
        {
            // URL tools may not have a path
            if (!string.Equals(tool.Type, ToolTypes.Url, StringComparison.OrdinalIgnoreCase))
            {
                result.AddError($"Path is required for {tool.Type} tools.");
            }
            return;
        }

        if (tool.Path.Length > MaxPathLength)
        {
            result.AddError($"Path must be less than {MaxPathLength} characters.");
        }

        // Check for path traversal attacks
        if (tool.Path.Contains("..", StringComparison.Ordinal))
        {
            result.AddError("Path contains invalid traversal sequence (..).");
        }

        // URL validation
        if (string.Equals(tool.Type, ToolTypes.Url, StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(tool.Path, UriKind.Absolute, out var uri))
            {
                result.AddError("URL path is not a valid absolute URI.");
            }
            else if (uri.Scheme != "http" && uri.Scheme != "https")
            {
                result.AddError("URL must use http:// or https:// scheme.");
            }
        }
    }

    private static void ValidateRuntimePath(ToolDefinition tool, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(tool.RuntimePath))
        {
            return;
        }

        if (tool.RuntimePath.Length > MaxPathLength)
        {
            result.AddError($"Runtime path must be less than {MaxPathLength} characters.");
        }

        // Check for path traversal
        if (tool.RuntimePath.Contains("..", StringComparison.Ordinal))
        {
            result.AddError("Runtime path contains invalid traversal sequence (..).");
        }
    }

    private static void ValidateCwd(ToolDefinition tool, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(tool.Cwd))
        {
            return;
        }

        if (tool.Cwd.Length > MaxPathLength)
        {
            result.AddError($"Working directory must be less than {MaxPathLength} characters.");
        }

        // Check for path traversal
        if (tool.Cwd.Contains("..", StringComparison.Ordinal))
        {
            result.AddError("Working directory contains invalid traversal sequence (..).");
        }
    }

    private static void ValidateDescription(ToolDefinition tool, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(tool.Description))
        {
            return;
        }

        if (tool.Description.Length > MaxDescriptionLength)
        {
            result.AddError($"Description must be less than {MaxDescriptionLength} characters.");
        }
    }
}
