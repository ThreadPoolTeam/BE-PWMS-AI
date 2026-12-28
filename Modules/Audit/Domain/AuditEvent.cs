namespace Audit.Domain;

internal sealed class AuditEvent
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public DateTimeOffset OccurredAt { get; init; }
    public Guid? ActorId { get; init; }
    public string? ActorName { get; init; }
    public required string Action { get; init; }
    public required string TargetType { get; init; }
    public Guid? TargetId { get; init; }
    public bool Succeeded { get; init; }
    public string? BeforeJson { get; init; }
    public string? AfterJson { get; init; }
    public string? Ip { get; init; }
    public string? Reason { get; init; }
    public required string TraceId { get; init; }
}
