using Authentication.Application;
using Authentication.Application.Features.ConfirmAuthenticatorSetup;
using Authentication.Application.Features.Login;
using Authentication.Application.Features.ResendLoginCode;
using Authentication.Application.Features.StartAuthenticatorSetup;
using Authentication.Application.Features.VerifyLogin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Authentication.Presentation;

/// <summary>The second step of a login. The cookie set by the first step tells which login it belongs to.</summary>
[Route("api/v1/auth/login")]
[EnableRateLimiting(AuthenticationModule.OtpLimit)]
[ProducesResponseType<ProblemDetails>(423)]
public sealed class LoginStepsController(TimeProvider clock) : IdentityController
{
    [HttpPost("verify")]
    [EndpointDescription("Bước 2 khi đăng nhập trả MFA_REQUIRED với method EMAIL hoặc APP. Nhận mã trong thư, mã trong ứng dụng xác thực hoặc mã khôi phục. rememberDevice chỉ có tác dụng với EMAIL.")]
    [ValidationErrorCode(IdentityCodes.OtpInvalid, "Mã xác thực không đúng hoặc đã hết hạn")]
    [AllowAnonymous, AllowAccountSetup]
    [ProducesResponseType<LoginResponse>(200)]
    public async Task<LoginResponse> Verify(VerifyLoginRequest request, [FromServices] IVerifyLogin handler, CancellationToken ct)
    {
        NoStore();
        var login = await handler.Execute(request, ChallengeToken, Actor, ct);
        if (login.DeviceToken is { } device)
            LoginCookies.WriteDevice(HttpContext, login.Grant.UserId, device, clock.GetUtcNow().AddDays(30));
        await SignIn(login.Grant);
        return new LoginResponse(login.Grant.EmailConfirmed, login.Grant.AccessExpiresAt);
    }

    [HttpPost("resend-code")]
    [AllowAnonymous, AllowAccountSetup]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Resend([FromServices] IResendLoginCode handler, CancellationToken ct)
    {
        await handler.Execute(ChallengeToken, Actor, ct);
        return NoContent();
    }

    [HttpPost("authenticator")]
    [EndpointDescription("Cài ứng dụng xác thực khi MFA_REQUIRED có method APP_SETUP. Gửi mã trong thư, nhận setupUri để vẽ mã QR.")]
    [ValidationErrorCode(IdentityCodes.OtpInvalid, "Mã xác thực không đúng hoặc đã hết hạn")]
    [AllowAnonymous, AllowAccountSetup]
    [ProducesResponseType<AuthenticatorSetup>(200)]
    public Task<AuthenticatorSetup> StartSetup(StartAuthenticatorSetupRequest request, [FromServices] IStartAuthenticatorSetup handler,
        CancellationToken ct)
    {
        NoStore();
        return handler.Execute(request, ChallengeToken, Actor, ct);
    }

    [HttpPost("authenticator/confirm")]
    [EndpointDescription("Nhập mã 6 số trong ứng dụng để hoàn tất cài đặt và đăng nhập. Mã khôi phục chỉ trả về một lần này.")]
    [ValidationErrorCode(IdentityCodes.OtpInvalid, "Mã xác thực không đúng hoặc đã hết hạn")]
    [AllowAnonymous, AllowAccountSetup]
    [ProducesResponseType<AuthenticatorLinkedResponse>(200)]
    public async Task<AuthenticatorLinkedResponse> ConfirmSetup(ConfirmAuthenticatorSetupRequest request,
        [FromServices] IConfirmAuthenticatorSetup handler, CancellationToken ct)
    {
        NoStore();
        var linked = await handler.Execute(request, ChallengeToken, Actor, ct);
        await SignIn(linked.Grant);
        return new AuthenticatorLinkedResponse(linked.Grant.EmailConfirmed, linked.Grant.AccessExpiresAt, linked.RecoveryCodes);
    }

    private string? ChallengeToken => LoginCookies.Read(Request).Challenge;

    private Task SignIn(SessionGrant grant)
    {
        LoginCookies.ClearChallenge(HttpContext);
        return SessionCookies.Write(HttpContext, grant);
    }
}
