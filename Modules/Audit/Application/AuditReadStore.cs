using BuildingBlocks.Exceptions;
using BuildingBlocks.Web;

namespace Audit.Application;

internal sealed record AuditWindow(DateTimeOffset From, DateTimeOffset To, Guid[] ActorIds, Guid? TargetId,
    string[] TargetTypes, string[] Actions, bool? Succeeded)
{
    public static AuditWindow FromFilter(AuditFilter filter, TimeProvider clock)
    {
        var to = filter.To?.ToUniversalTime() ?? clock.GetUtcNow();
        if (filter.From is null && to < DateTimeOffset.MinValue.AddDays(30)) throw InvalidRange();
        var from = filter.From?.ToUniversalTime() ?? to.AddDays(-30);
        if (to <= from || to - from > TimeSpan.FromDays(366)) throw InvalidRange();
        return new AuditWindow(from, to, filter.ActorId ?? [], filter.TargetId,
            Codes(filter.TargetType),
            Codes(filter.Action), filter.Succeeded);
    }

    private static string[] Codes(string[]? inputs) =>
        [.. (inputs ?? []).Select(RequestRules.Optional).OfType<string>().Select(code => code.ToUpperInvariant())];

    private static AppException InvalidRange() =>
        new(422, AuditCodes.Range, "Khoảng thời gian không hợp lệ hoặc vượt quá 366 ngày");
}

internal sealed record AuditDetailsRow(AuditEventView Event, string? Before, string? After);
internal sealed record AuditActionCount(string Action, bool Succeeded, int Count);

internal interface IAuditReadStore
{
    Task<AuditPage> List(AuditWindow filter, bool newestFirst, int page, int pageSize, CancellationToken ct);
    Task<AuditDetailsRow?> Get(Guid id, CancellationToken ct);
    Task<(AuditActionCount[] Counts, int Users)> CountDay(DateTimeOffset from, DateTimeOffset until, CancellationToken ct);
    Task<AuditDay[]> CountByDay(DateTimeOffset from, DateTimeOffset until, TimeSpan offset, CancellationToken ct);
    Task<AuditEventView[]> ForExport(AuditWindow filter, int limit, CancellationToken ct);
}
