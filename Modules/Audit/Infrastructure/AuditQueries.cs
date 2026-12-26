using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using Audit.Abstractions;
using Audit.Application;
using Audit.Application.Features.ExportAuditEvents;
using Audit.Application.Features.GetAuditEvent;
using Audit.Application.Features.ListAuditEvents;
using Audit.Application.Features.SummarizeAuditEvents;
using Audit.Domain;
using Audit.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using BuildingBlocks.Web;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;

namespace Audit.Infrastructure;

internal sealed class AuditQueries(AuditDbContext db, TimeProvider clock, IUnitOfWork unit, IAuditWriter writer)
    : IListAuditEvents, IGetAuditEvent, ISummarizeAuditEvents, IExportAuditEvents
{
    private const int ExportLimit = 10_000;
    private static readonly Expression<Func<AuditEvent, AuditEventView>> View = e =>
        new(e.Id, e.OccurredAt, e.ActorId, e.ActorName, e.Action, e.TargetType, e.TargetId,
            e.Succeeded, e.Ip, e.Reason, e.TraceId);

    public async Task<AuditPage> Execute(AuditListQuery filter, CancellationToken ct)
    {
        var query = Filter(filter);
        var items = await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
            .Select(View).ToArrayAsync(ct);
        return new AuditPage(items, await query.CountAsync(ct), filter.Page, filter.PageSize);
    }

    public async Task<AuditEventDetail> Execute(Guid id, CancellationToken ct)
    {
        var row = await db.Events.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new AppException(404, ApiCodes.NotFound, "Không tìm thấy sự kiện");
        return new AuditEventDetail(View.Compile()(row), Parse(row.BeforeJson), Parse(row.AfterJson));
    }

    public async Task<AuditSummary> Execute(DateOnly? day, CancellationToken ct)
    {
        var offset = TimeSpan.FromHours(7);
        var date = day ?? DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(offset).DateTime);
        if (date <= DateOnly.MinValue || date >= DateOnly.MaxValue)
            throw new AppException(422, AuditCodes.Range, "Ngày thống kê không hợp lệ");
        var from = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), offset).ToUniversalTime();
        var until = from.AddDays(1);
        var query = db.Events.AsNoTracking().Where(e => e.OccurredAt >= from && e.OccurredAt < until);
        var counts = await query.GroupBy(e => new { e.Action, e.Succeeded })
            .Select(g => new { g.Key.Action, g.Key.Succeeded, Count = g.Count() }).ToArrayAsync(ct);
        var users = await query.Where(e => e.Action == "LOGIN" && e.Succeeded && e.ActorId != null)
            .Select(e => e.ActorId).Distinct().CountAsync(ct);
        return new AuditSummary(date, counts.Where(x => x.Action == "LOGIN" && x.Succeeded).Sum(x => x.Count),
            users, counts.Where(x => x.Action == "LOGIN" && !x.Succeeded).Sum(x => x.Count),
            counts.GroupBy(x => x.Action).ToDictionary(g => g.Key, g => g.Sum(x => x.Count)));
    }

    public Task<byte[]> Execute(AuditFilter filter, AuditEntry actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var rows = await Filter(filter).Take(ExportLimit + 1).Select(View).ToArrayAsync(token);
            if (rows.Length > ExportLimit)
                throw new AppException(422, AuditCodes.ExportLimit, "Vui lòng thu hẹp bộ lọc để xuất tối đa 10.000 sự kiện");

            var csv = new StringBuilder("\uFEFF");
            csv.AppendLine("Thời điểm,Người thực hiện,Hành động,Loại đối tượng,Kết quả,IP,Lý do,Mã truy vết");
            foreach (var row in rows)
            {
                csv.AppendJoin(',', Cell(row.OccurredAt.ToString("O", CultureInfo.InvariantCulture)),
                    Cell(row.ActorName), Cell(row.Action), Cell(row.TargetType), Cell(row.Succeeded ? "Thành công" : "Thất bại"),
                    Cell(row.Ip), Cell(row.Reason), Cell(row.TraceId)).AppendLine();
            }

            await writer.AppendAsync(actor with { After = new { count = rows.Length, filter } }, token);
            return Encoding.UTF8.GetBytes(csv.ToString());
        }, ct);

    private IOrderedQueryable<AuditEvent> Filter(AuditFilter filter)
    {
        var to = filter.To?.ToUniversalTime() ?? clock.GetUtcNow();
        if (filter.From is null && to < DateTimeOffset.MinValue.AddDays(30))
            throw new AppException(422, AuditCodes.Range, "Khoảng thời gian không hợp lệ hoặc vượt quá 366 ngày");
        var from = filter.From?.ToUniversalTime() ?? to.AddDays(-30);
        if (to <= from || to - from > TimeSpan.FromDays(366))
            throw new AppException(422, AuditCodes.Range, "Khoảng thời gian không hợp lệ hoặc vượt quá 366 ngày");

        var query = db.Events.AsNoTracking().Where(e => e.OccurredAt >= from && e.OccurredAt <= to);
        if (filter.ActorId is { } user) query = query.Where(e => e.ActorId == user);
        if (filter.TargetId is { } target) query = query.Where(e => e.TargetId == target);
        if (filter.Succeeded is { } succeeded) query = query.Where(e => e.Succeeded == succeeded);
        if (RequestRules.Optional(filter.TargetType)?.ToUpperInvariant() is { } type) query = query.Where(e => e.TargetType == type);
        if (RequestRules.Optional(filter.Action)?.ToUpperInvariant() is { } action) query = query.Where(e => e.Action == action);
        return query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id);
    }

    private static JsonElement? Parse(string? json) => json is null ? null : JsonSerializer.Deserialize<JsonElement>(json);

    internal static string Cell(string? value)
    {
        value ??= string.Empty;
        var first = value.TrimStart().FirstOrDefault();
        if (first is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠' ||
            value.FirstOrDefault() is '\t' or '\r' or '\n')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
