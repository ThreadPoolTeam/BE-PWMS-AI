namespace Audit.Application.Features.CountAuditDays;

public sealed record AuditDaysQuery(DateOnly? From = null, DateOnly? To = null);

public interface ICountAuditDays
{
    Task<AuditDay[]> Execute(AuditDaysQuery query, CancellationToken ct);
}
