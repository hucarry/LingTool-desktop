namespace ToolHub.App.Validation;

/// <summary>
/// Validator interface for validating objects of type T.
/// </summary>
/// <typeparam name="T">The type to validate.</typeparam>
public interface IValidator<in T>
{
    /// <summary>
    /// Validates the specified value.
    /// </summary>
    /// <param name="value">The value to validate.</param>
    /// <returns>A validation result containing any errors found.</returns>
    ValidationResult Validate(T value);
}
