namespace BuildingBlocks.Exceptions;

public class AppException(int status, string code, string title,
    IReadOnlyDictionary<string, string[]>? errors = null) : Exception(title)
{
    public virtual IReadOnlyDictionary<string, object?>? Details => null;
    public int? RetryAfterSeconds { get; init; }
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyDictionary<string, string[]>? Errors { get; } = errors;
}
