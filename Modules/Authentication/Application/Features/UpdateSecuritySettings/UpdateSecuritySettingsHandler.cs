using FluentValidation;
using FluentValidation.Results;

namespace Authentication.Application.Features.UpdateSecuritySettings;

internal sealed class UpdateSecuritySettingsHandler(SettingsChanges settings) : IUpdateSecuritySettings
{
    public Task<SettingView> Execute(UpdateSecuritySettingsRequest request, OperationContext actor, CancellationToken ct) =>
        settings.Append(request.Version, request.Reason, actor, (current, _) =>
        {
            var policy = request.Value.Over(current);
            if (policy.IpFailedLoginLimitWithoutTurnstile > policy.IpFailedLoginLimit)
                throw new ValidationException([new ValidationFailure(
                    $"{nameof(request.Value)}.{nameof(policy.IpFailedLoginLimitWithoutTurnstile)}",
                    "Số lần sai khi bỏ qua Turnstile không được lớn hơn mức bình thường")]);
            return Task.FromResult(policy);
        }, ct);
}
