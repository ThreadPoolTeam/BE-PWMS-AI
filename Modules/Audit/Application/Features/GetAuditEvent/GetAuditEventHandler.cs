using System.Text.Json;
using BuildingBlocks.Exceptions;
using BuildingBlocks.Web;

namespace Audit.Application.Features.GetAuditEvent;

internal sealed class GetAuditEventHandler(IAuditReadStore store) : IGetAuditEvent
{
    public async Task<AuditEventDetail> Execute(Guid id, CancellationToken ct)
    {
        var result = await store.Get(id, ct) ?? throw new AppException(404, ApiCodes.NotFound, "Không tìm thấy sự kiện");
        return new AuditEventDetail(result.Event, Parse(result.Before), Parse(result.After));
    }

    private static JsonElement? Parse(string? json) => json is null ? null : JsonSerializer.Deserialize<JsonElement>(json);
}
