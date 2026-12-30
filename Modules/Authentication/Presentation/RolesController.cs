using Authentication.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Authentication.Application.Features.ListRoles;
using Authentication.Application.Features.GetRole;
using Authentication.Application.Features.CloneRole;
using Authentication.Application.Features.UpdateRole;
using Authentication.Application.Features.SetRolePermissions;
using Authentication.Application.Features.DeactivateRole;
using Authentication.Application.Features.ActivateRole;
using Authentication.Application.Features.ListPermissions;

namespace Authentication.Presentation;

[Route("api/v1")]
public sealed class RolesController : IdentityController
{
    [HttpGet("roles")]
    [Authorize(Policy = Access.ReadRoles)]
    [ProducesResponseType<PageResult<RoleView>>(200)]
    public Task<PageResult<RoleView>> List([FromQuery] RoleFilter filter, [FromServices] IListRoles handler, CancellationToken ct) =>
        handler.Execute(filter, Actor, ct);

    [HttpPost("roles")]
    [Authorize(Policy = Access.RoleManage)]
    [ProducesResponseType<RoleView>(201)]
    public async Task<IActionResult> Clone(CloneRoleRequest request, [FromServices] ICloneRole handler, CancellationToken ct)
    {
        var role = await handler.Execute(request, Actor, ct);
        return CreatedAtAction(nameof(Detail), new { id = role.Id }, role);
    }

    [HttpGet("roles/{id}")]
    [Authorize(Policy = Access.RoleManage)]
    [ProducesResponseType<RoleView>(200)]
    public Task<RoleView> Detail(Guid id, [FromServices] IGetRole handler, CancellationToken ct) => handler.Execute(id, ct);

    [HttpPut("roles/{id}")]
    [Authorize(Policy = Access.RoleManage)]
    [ProducesResponseType<RoleView>(200)]
    public Task<RoleView> Update(Guid id, UpdateRoleRequest request, [FromServices] IUpdateRole handler, CancellationToken ct) =>
        handler.Execute(id, request, Actor, ct);

    [HttpPut("roles/{id}/permissions")]
    [Authorize(Policy = Access.RoleManage)]
    [ProducesResponseType<RoleView>(200)]
    public Task<RoleView> SetPermissions(Guid id, SetRolePermissionsRequest request, [FromServices] ISetRolePermissions handler,
        CancellationToken ct) => handler.Execute(id, request, Actor, ct);

    [HttpPost("roles/{id}/deactivate")]
    [Authorize(Policy = Access.RoleManage)]
    [ProducesResponseType<RoleView>(200)]
    public Task<RoleView> Deactivate(Guid id, ReasonedChange request, [FromServices] IDeactivateRole handler, CancellationToken ct) =>
        handler.Execute(id, request, Actor, ct);

    [HttpPost("roles/{id}/activate")]
    [Authorize(Policy = Access.RoleManage)]
    [ProducesResponseType<RoleView>(200)]
    public Task<RoleView> Activate(Guid id, ReasonedChange request, [FromServices] IActivateRole handler, CancellationToken ct) =>
        handler.Execute(id, request, Actor, ct);

    [HttpGet("permissions")]
    [Authorize(Policy = Access.RoleManage)]
    [ProducesResponseType<PermissionView[]>(200)]
    public Task<PermissionView[]> Permissions([FromServices] IListPermissions handler, CancellationToken ct) => handler.Execute(ct);
}
