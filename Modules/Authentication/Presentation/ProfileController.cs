using Authentication.Application;
using Authentication.Application.Features.ChangePassword;
using Authentication.Application.Features.DeleteAvatar;
using Authentication.Application.Features.GetAvatar;
using Authentication.Application.Features.GetProfile;
using Authentication.Application.Features.ListSessions;
using Authentication.Application.Features.RevokeSession;
using Authentication.Application.Features.UpdateAvatar;
using Authentication.Application.Features.UpdateProfile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Authentication.Presentation;

[Route("api/v1/profile")]
[Authorize(Policy = Access.SignedIn)]
public sealed class ProfileController : IdentityController
{
    [HttpGet]
    [AllowAccountSetup]
    [ProducesResponseType<UserView>(200)]
    public Task<UserView> Profile([FromServices] IGetProfile handler, CancellationToken ct) => handler.Execute(Actor, ct);

    [HttpPut]
    [ProducesResponseType<UserView>(200)]
    public Task<UserView> Update(UpdateProfileRequest request, [FromServices] IUpdateProfile handler, CancellationToken ct) =>
        handler.Execute(request, Actor, ct);

    [HttpPut("password")]
    [AllowAccountSetup(EmailVerification = false)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, [FromServices] IChangePassword handler, CancellationToken ct)
    {
        await handler.Execute(request, Actor, ct);
        return NoContent();
    }

    [HttpGet("avatar")]
    [AllowAccountSetup]
    [ProducesResponseType<FileResult>(200)]
    public async Task<FileResult> Avatar([FromServices] IGetAvatar handler, CancellationToken ct)
    {
        var file = await handler.Execute(Actor.UserId!.Value, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        NoStore();
        return File(file.Content, file.ContentType);
    }

    [HttpPut("avatar")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MultipartFileRequest.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MultipartFileRequest.MaxRequestBytes)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Upload([FromForm] MultipartFileRequest request, [FromServices] IUpdateAvatar handler,
        CancellationToken ct)
    {
        await using var stream = request.File!.OpenReadStream();
        await handler.Execute(stream, request.File.Length, Actor, ct);
        return NoContent();
    }

    [HttpDelete("avatar")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Delete([FromServices] IDeleteAvatar handler, CancellationToken ct)
    {
        await handler.Execute(Actor, ct);
        return NoContent();
    }

    [HttpGet("sessions")]
    [ProducesResponseType<PageResult<SessionView>>(200)]
    public Task<PageResult<SessionView>> Sessions([FromServices] IListSessions handler, CancellationToken ct,
        [FromQuery] PagingRequest pagination) => handler.Execute(pagination.Page, pagination.PageSize, Actor, ct);

    [HttpDelete("sessions/{id}")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Revoke(Guid id, [FromServices] IRevokeSession handler, CancellationToken ct)
    {
        await handler.Execute(id, Actor, ct);
        if (id == Actor.SessionId) SessionCookies.Clear(HttpContext);
        return NoContent();
    }
}
