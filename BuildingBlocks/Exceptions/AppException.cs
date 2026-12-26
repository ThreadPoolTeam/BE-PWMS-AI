namespace BuildingBlocks.Exceptions;

/// <summary>An expected failure that maps to an HTTP status and a stable error code.</summary>
public sealed class AppException(int status, string code, string title) : Exception(title)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
