using Authentication.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Authentication.Application.Features.GetSecuritySettings;
using Authentication.Application.Features.UpdateSecuritySettings;
using Authentication.Application.Features.ListSecurityRevisions;
using Authentication.Application.Features.RestoreSecurityRevision;

namespace Authentication.Presentation;

[Route("api/v1/security-settings")]
[Authorize(Policy = Access.ConfigManage)]
public sealed class SecuritySettingsController : IdentityController
{
    [HttpGet]
    [ProducesResponseType<SettingView>(200)]
    public Task<SettingView> Current([FromServices] IGetSecuritySettings handler, CancellationToken ct) => handler.Execute(ct);

    [HttpPut]
    [ProducesResponseType<SettingView>(200)]
    public Task<SettingView> Update(UpdateSecuritySettingsRequest request, [FromServices] IUpdateSecuritySettings handler,
        CancellationToken ct) => handler.Execute(request, Actor, ct);

    [HttpGet("revisions")]
    [ProducesResponseType<PageResult<SettingView>>(200)]
    public Task<PageResult<SettingView>> History([FromServices] IListSecurityRevisions handler, CancellationToken ct,
        [FromQuery] PagingRequest pagination) => handler.Execute(pagination.Page, pagination.PageSize, ct);

    [HttpPost("revisions/{revision}/restore")]
    [ProducesResponseType<SettingView>(200)]
    public Task<SettingView> Restore(int revision, ReasonedChange request, [FromServices] IRestoreSecurityRevision handler,
        CancellationToken ct) => handler.Execute(revision, request, Actor, ct);
}
