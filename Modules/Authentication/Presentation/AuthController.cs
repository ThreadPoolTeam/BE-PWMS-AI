using Authentication.Application.Features.ConfirmEmailVerification;
using Authentication.Application.Features.ForgotPassword;
using Authentication.Application.Features.GetAntiforgery;
using Authentication.Application.Features.GetPasswordPolicy;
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

    [HttpGet("password-policy")]
    [EndpointDescription("Độ dài tối thiểu của mật khẩu, để hướng dẫn người đặt mật khẩu khi chưa đăng nhập.")]
    [AllowAnonymous, AllowAccountSetup]
    [ProducesResponseType<PasswordPolicyResponse>(200)]
    public Task<PasswordPolicyResponse> PasswordPolicy([FromServices] IGetPasswordPolicy handler, CancellationToken ct) =>
        handler.Execute(ct);

    [HttpPost("login")]
    [AllowAnonymous, AllowAccountSetup, EnableRateLimiting(AuthenticationModule.LoginLimit)]
    [EndpointDescription("Trả MFA_REQUIRED kèm method khi mật khẩu đúng nhưng còn bước 2. Chưa có phiên cho đến khi bước 2 xong.")]
    [ProducesResponseType<LoginResponse>(200)]
    [ProducesResponseType<ProblemDetails>(423)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<LoginResponse> Login(LoginRequest request, [FromServices] ILogin handler, CancellationToken ct)
    {
        NoStore();
        var result = await handler.Execute(request, LoginCookies.Read(Request), Actor, ct);
        if (result.Pending is { } pending)
        {
            LoginCookies.WriteChallengeOnResponse(HttpContext, pending);
            throw new Errors.MfaRequired(pending);
        }

        var grant = result.Grant!;
        await SessionCookies.Write(HttpContext, grant);
        return new LoginResponse(grant.EmailConfirmed, grant.AccessExpiresAt);
    }

    [HttpPost("refresh")]
    [AllowAnonymous, AllowAccountSetup]
    [ProducesResponseType<RefreshResponse>(200)]
    public async Task<RefreshResponse> Refresh([FromServices] IRefreshSession handler, CancellationToken ct)
    {
        var grant = await handler.Execute(Request.Cookies[SessionCookies.RefreshName], Actor, ct);
        NoStore();
        await SessionCookies.Write(HttpContext, grant);
        return new RefreshResponse(grant.EmailConfirmed, grant.AccessExpiresAt);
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
    [ProducesResponseType<ProblemDetails>(503)]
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
    [Authorize(Policy = Access.SignedIn), AllowAccountSetup, EnableRateLimiting(AuthenticationModule.OtpLimit)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> SendVerification([FromServices] ISendEmailVerification handler, CancellationToken ct)
    {
        await handler.Execute(Actor, ct);
        return NoContent();
    }

    [HttpPost("email-verification/confirm")]
    [ValidationErrorCode(IdentityCodes.OtpInvalid, "Mã xác thực không đúng hoặc đã hết hạn")]
    [Authorize(Policy = Access.SignedIn), AllowAccountSetup, EnableRateLimiting(AuthenticationModule.OtpLimit)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> ConfirmVerification(ConfirmEmailVerificationRequest request,
        [FromServices] IConfirmEmailVerification handler, CancellationToken ct)
    {
        await handler.Execute(request, Actor, ct);
        return NoContent();
    }
}
