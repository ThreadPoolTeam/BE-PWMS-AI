using Authentication.Application.Features.ConfirmEmailVerification;
using Authentication.Application.Features.ForgotPassword;
using Authentication.Application.Features.GetAntiforgery;
using Authentication.Application.Features.Login;
using Authentication.Application.Features.Logout;
using Authentication.Application.Features.RefreshSession;
using Authentication.Application.Features.ResetPassword;
using Authentication.Application.Features.SendEmailVerification;
using Authentication.Application.Features.VerifyPasswordResetOtp;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Authentication.Application;

namespace Authentication.Presentation;

[Route("api/v1/auth")]
public sealed class AuthController : IdentityController
{
    [HttpGet("antiforgery")]
    [AllowAnonymous, AllowAccountSetup]
    [ProducesResponseType<AntiforgeryResponse>(200)]
    public AntiforgeryResponse Antiforgery([FromServices] IGetAntiforgery handler)
    {

        NoStore();
        return handler.Execute();
    }

    [HttpPost("login")]
    [AllowAnonymous, EnableRateLimiting(AuthenticationModule.LoginLimit)]
    [ProducesResponseType<LoginResponse>(200)]
    public async Task<LoginResponse> Login(LoginRequest request, [FromServices] ILogin handler, CancellationToken ct)
    {
        var grant = await handler.Execute(request, Actor, ct);
        NoStore();
        await SessionCookies.Write(HttpContext, grant);
        return new LoginResponse(grant.MustChangePassword, grant.EmailConfirmed, grant.AccessExpiresAt);
    }

    [HttpPost("refresh")]
    [AllowAnonymous, AllowAccountSetup]
    [ProducesResponseType<RefreshResponse>(200)]
    public async Task<RefreshResponse> Refresh([FromServices] IRefreshSession handler, CancellationToken ct)
    {
        var grant = await handler.Execute(Request.Cookies[SessionCookies.RefreshName], Actor, ct);
        NoStore();
        await SessionCookies.Write(HttpContext, grant);
        return new RefreshResponse(grant.MustChangePassword, grant.EmailConfirmed, grant.AccessExpiresAt);
    }

    [HttpPost("logout")]
    [EndpointDescription("Có thể gọi lại khi phiên đã kết thúc. Với CSRF hợp lệ, kể cả khi thiếu cả hai cookie phiên, API trả 204 và gửi lệnh xóa cả hai cookie.")]
    [AllowAnonymous, AllowAccountSetup]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Logout([FromServices] ILogout handler, CancellationToken ct)
    {
        NoStore();
        SessionCookies.ClearOnResponse(HttpContext);
        await handler.Execute(Request.Cookies[SessionCookies.RefreshName], Actor, ct);
        return NoContent();
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous, AllowAccountSetup, SilentValidationFailure]
    [ProducesResponseType(204)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, [FromServices] IForgotPassword handler,
        CancellationToken ct)
    {
        await handler.Execute(request, Actor, ct);
        return NoContent();
    }

    [HttpPost("forgot-password/verify-otp")]
    [ValidationErrorCode(IdentityCodes.OtpInvalid, "Mã xác thực không đúng hoặc đã hết hạn")]
    [AllowAnonymous, AllowAccountSetup, EnableRateLimiting(AuthenticationModule.OtpLimit)]
    [ProducesResponseType<ResetTokenResponse>(200)]
    public async Task<ResetTokenResponse> VerifyResetOtp(VerifyPasswordResetOtpRequest request,
        [FromServices] IVerifyPasswordResetOtp handler, CancellationToken ct)
    {
        NoStore();
        return await handler.Execute(request, Actor, ct);
    }

    [HttpPost("reset-password")]
    [AllowAnonymous, AllowAccountSetup, EnableRateLimiting(AuthenticationModule.OtpLimit)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request,
        [FromServices] IResetPassword handler, CancellationToken ct)
    {
        await handler.Execute(request, Actor, ct);
        return NoContent();
    }

    [HttpPost("email-verification/send")]
    [Authorize(Policy = Access.SignedIn), AllowAccountSetup(PasswordChange = false), EnableRateLimiting(AuthenticationModule.OtpLimit)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> SendVerification([FromServices] ISendEmailVerification handler, CancellationToken ct)
    {
        await handler.Execute(Actor, ct);
        return NoContent();
    }

    [HttpPost("email-verification/confirm")]
    [ValidationErrorCode(IdentityCodes.OtpInvalid, "Mã xác thực không đúng hoặc đã hết hạn")]
    [Authorize(Policy = Access.SignedIn), AllowAccountSetup(PasswordChange = false), EnableRateLimiting(AuthenticationModule.OtpLimit)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> ConfirmVerification(ConfirmEmailVerificationRequest request,
        [FromServices] IConfirmEmailVerification handler, CancellationToken ct)
    {
        await handler.Execute(request, Actor, ct);
        return NoContent();
    }
}
