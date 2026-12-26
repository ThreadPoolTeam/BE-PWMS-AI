using BuildingBlocks.Exceptions;

namespace Audit.Application.Features.SummarizeAuditEvents;

internal sealed class SummarizeAuditEventsHandler(IAuditReadStore store, TimeProvider clock) : ISummarizeAuditEvents
{
    public async Task<AuditSummary> Execute(DateOnly? day, CancellationToken ct)
    {
        var offset = TimeSpan.FromHours(7);
        var date = day ?? DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(offset).DateTime);
        if (date <= DateOnly.MinValue || date >= DateOnly.MaxValue)
            throw new AppException(422, AuditCodes.Range, "Ngày thống kê không hợp lệ");

        var from = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), offset).ToUniversalTime();
        var result = await store.CountDay(from, from.AddDays(1), ct);
        return new AuditSummary(date, result.Counts.Where(x => x.Action == "LOGIN" && x.Succeeded).Sum(x => x.Count),
            result.Users, result.Counts.Where(x => x.Action == "LOGIN" && !x.Succeeded).Sum(x => x.Count),
            result.Counts.GroupBy(x => x.Action).ToDictionary(g => g.Key, g => g.Sum(x => x.Count)));
    }
}
