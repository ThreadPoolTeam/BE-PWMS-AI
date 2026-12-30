using BuildingBlocks.Exceptions;

namespace Audit.Application.Features.CountAuditDays;

internal sealed class CountAuditDaysHandler(IAuditReadStore store, TimeProvider clock) : ICountAuditDays
{
    private const int DefaultDays = 7;
    private const int MaxDays = 366;

    public async Task<AuditDay[]> Execute(AuditDaysQuery query, CancellationToken ct)
    {
        var to = query.To ?? VietnamDay.Of(clock.GetUtcNow());
        if (to.DayNumber < MaxDays || to >= DateOnly.MaxValue) throw InvalidRange();
        var from = query.From ?? to.AddDays(1 - DefaultDays);
        var length = to.DayNumber - from.DayNumber + 1;
        if (length is < 1 or > MaxDays) throw InvalidRange();

        var counted = (await store.CountByDay(VietnamDay.Start(from), VietnamDay.Start(to.AddDays(1)),
            VietnamDay.Offset, ct)).ToDictionary(d => d.Day);
        return [.. Enumerable.Range(0, length).Select(from.AddDays)
            .Select(day => counted.GetValueOrDefault(day) ?? new AuditDay(day, 0, 0, 0, 0))];
    }

    private static AppException InvalidRange() =>
        new(422, AuditCodes.Range, "Khoảng ngày không hợp lệ hoặc vượt quá 366 ngày");
}
