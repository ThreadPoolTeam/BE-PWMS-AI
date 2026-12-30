using System.Linq.Expressions;
using Audit.Application;
using Audit.Domain;
using Audit.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Audit.Infrastructure;

internal sealed class AuditQueries(AuditDbContext db) : IAuditReadStore
{
    private static readonly Expression<Func<AuditEvent, AuditEventView>> View = e =>
        new(e.Id, e.OccurredAt, e.ActorId, e.ActorName, e.Action, e.TargetType, e.TargetId,
            e.Succeeded, e.Ip, e.Reason, e.TraceId);

    public async Task<AuditPage> List(AuditWindow filter, bool newestFirst, int page, int pageSize, CancellationToken ct)
    {
        var query = Filter(filter);
        var sorted = newestFirst ? NewestFirst(query) : query.OrderBy(e => e.OccurredAt).ThenBy(e => e.Id);
        var items = await sorted.Skip((page - 1) * pageSize).Take(pageSize).Select(View).ToArrayAsync(ct);
        return new AuditPage(items, await query.CountAsync(ct), page, pageSize);
    }

    public async Task<AuditDetailsRow?> Get(Guid id, CancellationToken ct)
    {
        var row = await db.Events.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct);
        return row is null ? null : new AuditDetailsRow(View.Compile()(row), row.BeforeJson, row.AfterJson);
    }

    public async Task<(AuditActionCount[] Counts, int Users)> CountDay(DateTimeOffset from, DateTimeOffset until,
        CancellationToken ct)
    {
        var query = db.Events.AsNoTracking().Where(e => e.OccurredAt >= from && e.OccurredAt < until);
        var counts = await query.GroupBy(e => new { e.Action, e.Succeeded })
            .Select(g => new AuditActionCount(g.Key.Action, g.Key.Succeeded, g.Count())).ToArrayAsync(ct);
        var users = await query.Where(e => e.Action == "LOGIN" && e.Succeeded && e.ActorId != null)
            .Select(e => e.ActorId).Distinct().CountAsync(ct);
        return (counts, users);
    }

    public Task<AuditDay[]> CountByDay(DateTimeOffset from, DateTimeOffset until, TimeSpan offset, CancellationToken ct) =>
        db.Events.AsNoTracking().Where(e => e.OccurredAt >= from && e.OccurredAt < until)
            .Select(e => new { Day = DateOnly.FromDateTime(e.OccurredAt.UtcDateTime + offset), e.Succeeded,
                IsLogin = e.Action == "LOGIN" })
            .GroupBy(e => e.Day)
            .Select(g => new AuditDay(g.Key, g.Count(), g.Count(e => !e.Succeeded),
                g.Count(e => e.IsLogin && e.Succeeded), g.Count(e => e.IsLogin && !e.Succeeded)))
            .ToArrayAsync(ct);

    public Task<AuditEventView[]> ForExport(AuditWindow filter, int limit, CancellationToken ct) =>
        NewestFirst(Filter(filter)).Take(limit).Select(View).ToArrayAsync(ct);

    private IQueryable<AuditEvent> Filter(AuditWindow filter)
    {
        var query = db.Events.AsNoTracking().Where(e => e.OccurredAt >= filter.From && e.OccurredAt <= filter.To);
        if (filter.ActorIds.Length > 0) query = query.Where(e => filter.ActorIds.Contains(e.ActorId!.Value));
        if (filter.TargetId is { } target) query = query.Where(e => e.TargetId == target);
        if (filter.Succeeded is { } succeeded) query = query.Where(e => e.Succeeded == succeeded);
        if (filter.TargetTypes.Length + filter.Actions.Length > 0)
            query = query.Where(e => filter.TargetTypes.Contains(e.TargetType) || filter.Actions.Contains(e.Action));
        return query;
    }

    private static IOrderedQueryable<AuditEvent> NewestFirst(IQueryable<AuditEvent> query) =>
        query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id);
}
