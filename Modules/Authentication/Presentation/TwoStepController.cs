using Authentication.Application;
using Authentication.Application.Features.ForgetDevices;
using Authentication.Application.Features.GetTwoStep;
using Authentication.Application.Features.ReplaceRecoveryCodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Authentication.Presentation;

/// <summary>Remembered devices and recovery codes of the signed-in person. Under /auth, where the browser sends the device cookies.</summary>
[Route("api/v1/auth/two-step")]
[Authorize(Policy = Access.SignedIn)]
public sealed class TwoStepController : IdentityController
{
    [HttpGet]
    [EndpointDescription("Cách đăng nhập bước 2 của người đang đăng nhập. recoveryCodesLeft chỉ có với APP, devices chỉ có với EMAIL.")]
    [ProducesResponseType<TwoStepView>(200)]
    public Task<TwoStepView> Get([FromServices] IGetTwoStep handler, CancellationToken ct) =>
        handler.Execute(LoginCookies.Read(Request).Devices, Actor, ct);

    [HttpDelete("devices/{id}")]
    [EndpointDescription("Quên một thiết bị đã nhớ. Phiên đang mở trên thiết bị đó không bị ngắt.")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Forget(Guid id, [FromServices] IForgetDevices handler, CancellationToken ct)
    {
        await handler.Execute(id, Actor, ct);
        return NoContent();
    }

    [HttpDelete("devices")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> ForgetAll([FromServices] IForgetDevices handler, CancellationToken ct)
    {
        await handler.Execute(null, Actor, ct);
        return NoContent();
    }

    [HttpPost("recovery-codes")]
    [EndpointDescription("Tạo 10 mã dự phòng mới bằng mã 6 số trong ứng dụng xác thực. Các mã cũ hết hiệu lực, mã mới chỉ trả về một lần này.")]
    [EnableRateLimiting(AuthenticationModule.OtpLimit)]
    [ValidationErrorCode(IdentityCodes.OtpInvalid, "Mã xác thực không đúng hoặc đã hết hạn")]
    [ProducesResponseType<RecoveryCodesResponse>(200)]
    public Task<RecoveryCodesResponse> ReplaceCodes(ReplaceRecoveryCodesRequest request, [FromServices] IReplaceRecoveryCodes handler,
        CancellationToken ct)
    {
        NoStore();
        return handler.Execute(request, Actor, ct);
    }
}
