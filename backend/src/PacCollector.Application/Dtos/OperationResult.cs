namespace PacCollector.Application.Dtos;

// resultado de una operacion que puede rechazar lo que le pidieron.
// Si Ok es false, Errors dice por que.
public sealed record OperationResult(bool Ok, IReadOnlyList<string> Errors)
{
    public static OperationResult Success() => new(true, Array.Empty<string>());
    public static OperationResult Invalid(params string[] errors) => new(false, errors);
    public static OperationResult Invalid(IReadOnlyList<string> errors) => new(false, errors);
}
