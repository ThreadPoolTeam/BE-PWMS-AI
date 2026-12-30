using System.Diagnostics;
using System.Security.Claims;
using Audit.Abstractions;
using Audit.Application;
using Audit.Application.Features.CountAuditDays;
using Audit.Application.Features.ExportAuditEvents;
using Audit.Application.Features.GetAuditEvent;
using Audit.Application.Features.ListAuditEvents;
using Audit.Application.Features.SummarizeAuditEvents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Audit.Presentation;

[ApiController]
[Route("api/v1/audit-events")]
[Authorize(Policy = AuditPermission.View)]
[ProducesResponseType<ProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ProblemDetails>(406)]
[ProducesResponseType<ProblemDetails>(422)]
public sealed class AuditController : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AuditPage>(200)]
    public Task<AuditPage> List([FromQuery] AuditListQuery filter, [FromServices] IListAuditEvents handler,
        CancellationToken ct) => handler.Execute(filter, ct);

    [HttpGet("{id}")]
    [ProducesResponseType<AuditEventDetail>(200)]
    public Task<AuditEventDetail> Detail(Guid id, [FromServices] IGetAuditEvent handler, CancellationToken ct) =>
        handler.Execute(id, ct);

    [HttpGet("summary")]
    [ProducesResponseType<AuditSummary>(200)]
    public Task<AuditSummary> Summary([FromQuery] DateOnly? day, [FromServices] ISummarizeAuditEvents handler,
        CancellationToken ct) => handler.Execute(day, ct);

    [HttpGet("daily")]
    [ProducesResponseType<AuditDay[]>(200)]
    public Task<AuditDay[]> Daily([FromQuery] AuditDaysQuery query, [FromServices] ICountAuditDays handler,
        CancellationToken ct) => handler.Execute(query, ct);

    [HttpGet("export")]
    [Produces("text/csv")]
    [ProducesResponseType<FileResult>(200)]
    public async Task<FileResult> Export([FromQuery] AuditFilter filter, [FromServices] IExportAuditEvents handler,
        CancellationToken ct)
    {
        var actorId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var entry = new AuditEntry("AUDIT_EXPORTED", "AUDIT", null, actorId, User.Identity?.Name,
            HttpContext.Connection.RemoteIpAddress?.ToString(), Activity.Current?.TraceId.ToString() ?? HttpContext.TraceIdentifier);
        return File(await handler.Execute(filter, entry, ct), "text/csv; charset=utf-8", "nhat-ky.csv");
    }
}
