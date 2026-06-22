namespace ToolHub.App.Validation;

/// <summary>
/// Result of a validation operation.
/// </summary>
public sealed class ValidationResult
{
    public bool IsValid => Errors.Count == 0;

    public List<string> Errors { get; }

    public ValidationResult()
    {
        Errors = new List<string>();
    }

    public ValidationResult(IEnumerable<string> errors)
    {
        Errors = new List<string>(errors);
    }

    public void AddError(string error)
    {
        Errors.Add(error);
    }

    public void Merge(ValidationResult other)
    {
        Errors.AddRange(other.Errors);
    }

    public override string ToString()
    {
        return IsValid ? "Valid" : string.Join("; ", Errors);
    }
}
