using System.Globalization;
using System.Text;
using Audit.Abstractions;
using BuildingBlocks.Exceptions;
using Pwms.Persistence;

namespace Audit.Application.Features.ExportAuditEvents;

internal sealed class ExportAuditEventsHandler(IAuditReadStore store, IAuditWriter writer, IUnitOfWork unit, TimeProvider clock)
    : IExportAuditEvents
{
    private const int ExportLimit = 10_000;

    public Task<byte[]> Execute(AuditFilter filter, AuditEntry actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var rows = await store.ForExport(AuditWindow.FromFilter(filter, clock), ExportLimit + 1, token);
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

    private static string Cell(string? value)
    {
        value ??= string.Empty;
        var first = value.TrimStart().FirstOrDefault();
        if (first is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠' ||
            value.FirstOrDefault() is '\t' or '\r' or '\n')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
