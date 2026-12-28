namespace Audit.Application.Features.SummarizeAuditEvents;

public interface ISummarizeAuditEvents
{
    Task<AuditSummary> Execute(DateOnly? day, CancellationToken ct);
}
