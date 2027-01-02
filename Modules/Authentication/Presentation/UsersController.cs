using Authentication.Application;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Authentication.Application.Features.ResetTwoStep;
using Authentication.Application.Features.ListDepartments;
using Authentication.Application.Features.ListUsers;
using Authentication.Application.Features.SummarizeUsers;
using Authentication.Application.Features.GetUser;
using Authentication.Application.Features.CreateUser;
using Authentication.Application.Features.UpdateUser;
using Authentication.Application.Features.AssignUserRoles;
using Authentication.Application.Features.DeactivateUser;
using Authentication.Application.Features.ActivateUser;
using Authentication.Application.Features.UnlockUser;
using Authentication.Application.Features.RevokeUserSessions;
using Authentication.Application.Features.GetAvatar;
using Authentication.Application.Features.GetImportTemplate;
using Authentication.Application.Features.ImportUsers;
using Authentication.Application.Features.GetUserImport;
using Authentication.Application.Features.ResendInvitation;

namespace Authentication.Presentation;

[Route("api/v1/users")]
public sealed class UsersController : IdentityController
{
    [HttpGet]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<PageResult<UserView>>(200)]
    public Task<PageResult<UserView>> List([FromQuery] UserFilter filter, [FromServices] IListUsers handler, CancellationToken ct) =>
        handler.Execute(filter, ct);

    [HttpGet("summary")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserSummary>(200)]
    public Task<UserSummary> Summary([FromQuery] UserSummaryFilter filter, [FromServices] ISummarizeUsers handler,
        CancellationToken ct) => handler.Execute(filter, ct);

    [HttpGet("departments")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<DepartmentView[]>(200)]
    public Task<DepartmentView[]> Departments([FromServices] IListDepartments handler, CancellationToken ct) =>
        handler.Execute(ct);

    [HttpPost]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserView>(201)]
    public async Task<IActionResult> Create(CreateUserRequest request, [FromServices] ICreateUser handler, CancellationToken ct)
    {
        var user = await handler.Execute(request, Actor, ct);
        return CreatedAtAction(nameof(Detail), new { id = user.Id }, user);
    }

    [HttpGet("{id}")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserView>(200)]
    public Task<UserView> Detail(Guid id, [FromServices] IGetUser handler, CancellationToken ct) => handler.Execute(id, ct);

    [HttpPut("{id}")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserView>(200)]
    public Task<UserView> Update(Guid id, UpdateUserRequest request, [FromServices] IUpdateUser handler, CancellationToken ct) =>
        handler.Execute(id, request, Actor, ct);

    [HttpPut("{id}/roles")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserView>(200)]
    public Task<UserView> AssignRoles(Guid id, AssignUserRolesRequest request, [FromServices] IAssignUserRoles handler, CancellationToken ct) =>
        handler.Execute(id, request, Actor, ct);

    [HttpPost("{id}/deactivate")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserView>(200)]
    public Task<UserView> Deactivate(Guid id, ReasonedChange request, [FromServices] IDeactivateUser handler, CancellationToken ct) =>
        handler.Execute(id, request, Actor, ct);

    [HttpPost("{id}/activate")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserView>(200)]
    public Task<UserView> Activate(Guid id, ReasonedChange request, [FromServices] IActivateUser handler, CancellationToken ct) =>
        handler.Execute(id, request, Actor, ct);

    [HttpPost("{id}/unlock")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserView>(200)]
    public Task<UserView> Unlock(Guid id, ReasonedChange request, [FromServices] IUnlockUser handler, CancellationToken ct) =>
        handler.Execute(id, request, Actor, ct);

    [HttpPost("{id}/reset-two-step")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserView>(200)]
    public Task<UserView> ResetTwoStep(Guid id, ReasonedChange request, [FromServices] IResetTwoStep handler, CancellationToken ct) =>
        handler.Execute(id, request, Actor, ct);

    [HttpPost("{id}/revoke-sessions")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> RevokeSessions(Guid id, ReasonedChange request, [FromServices] IRevokeUserSessions handler, CancellationToken ct)
    {
        await handler.Execute(id, request, Actor, ct);
        return NoContent();
    }

    [HttpPost("{id}/resend-invitation")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> ResendInvitation(Guid id, ReasonedChange request, [FromServices] IResendInvitation handler, CancellationToken ct)
    {
        await handler.Execute(id, request, Actor, ct);
        return NoContent();
    }

    [HttpGet("{id}/avatar")]
    [Authorize(Policy = Access.SignedIn)]
    [ProducesResponseType<FileResult>(200)]
    public async Task<FileResult> Avatar(Guid id, [FromServices] IGetAvatar handler, CancellationToken ct)
    {
        var file = await handler.Execute(id, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        NoStore();
        return File(file.Content, file.ContentType);
    }

    [HttpGet("import-template")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<FileResult>(200)]
    public async Task<FileResult> ImportTemplate([FromServices] IGetImportTemplate handler, CancellationToken ct) =>
        File(await handler.Execute(Actor, ct), IGetImportTemplate.ContentType, "mau-nhap-nguoi-dung.xlsx");

    [HttpPost("import")]
    [Authorize(Policy = Access.UserManage)]
    [EnableRateLimiting(AuthenticationModule.ImportLimit)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MultipartFileRequest.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MultipartFileRequest.MaxRequestBytes)]
    [ProducesResponseType<UserImportResponse>(200)]
    [ProducesResponseType<UserImportResponse>(201)]
    public async Task<IActionResult> Import([FromForm] MultipartFileRequest request, [FromQuery] ImportQuery query,
        [FromServices] IImportUsers handler, CancellationToken ct)
    {
        var file = request.File!;
        await using var stream = file.OpenReadStream();
        var result = await handler.Execute(stream, file.FileName, file.Length, query.DryRun, Actor, ct);
        return result.Id is { } id ? CreatedAtAction(nameof(ImportStatus), new { id }, result) : Ok(result);
    }

    [HttpGet("imports/{id}")]
    [Authorize(Policy = Access.UserManage)]
    [ProducesResponseType<UserImportStatus>(200)]
    public Task<UserImportStatus> ImportStatus(Guid id, [FromServices] IGetUserImport handler, CancellationToken ct) =>
        handler.Execute(id, Actor, ct);
}
