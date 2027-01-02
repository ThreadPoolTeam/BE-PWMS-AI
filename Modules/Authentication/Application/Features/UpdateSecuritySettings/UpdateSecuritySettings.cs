using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.UpdateSecuritySettings;

public sealed record UpdateSecuritySettingsRequest(int Version, SecurityPolicyInput Value, string Reason);

/// <summary>The optional fields were added later. A client that does not know them leaves them out, which keeps the current values.</summary>
public sealed record SecurityPolicyInput(
    int PasswordMinLength, int PasswordHistoryCount, int FailedLoginLimit, int FailedLoginWindowMinutes,
    int LockoutMinutes, int SessionIdleMinutes, int SessionMaxHours,
    int? IpFailedLoginLimit = null, int? IpFailedLoginLimitWithoutTurnstile = null, int? IpBlockMinutes = null,
    bool? SkipTurnstile = null, int? LockedAccountsAlertCount = null, int? LockedAccountsAlertWindowMinutes = null,
    int? ResetCodesAlertCount = null, int? AlertGroupingMinutes = null)
{
    internal SecurityPolicy Over(SecurityPolicy current) => new(
        PasswordMinLength, PasswordHistoryCount, FailedLoginLimit, FailedLoginWindowMinutes, LockoutMinutes, SessionIdleMinutes, SessionMaxHours,
        IpFailedLoginLimit ?? current.IpFailedLoginLimit,
        IpFailedLoginLimitWithoutTurnstile ?? current.IpFailedLoginLimitWithoutTurnstile,
        IpBlockMinutes ?? current.IpBlockMinutes, SkipTurnstile ?? current.SkipTurnstile,
        LockedAccountsAlertCount ?? current.LockedAccountsAlertCount,
        LockedAccountsAlertWindowMinutes ?? current.LockedAccountsAlertWindowMinutes,
        ResetCodesAlertCount ?? current.ResetCodesAlertCount, AlertGroupingMinutes ?? current.AlertGroupingMinutes);
}

public interface IUpdateSecuritySettings
{
    Task<SettingView> Execute(UpdateSecuritySettingsRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class UpdateSecuritySettingsValidator : AbstractValidator<UpdateSecuritySettingsRequest>
{
    private static readonly SecurityPolicy Defaults = new(0, 0, 0, 0, 0, 0, 0);

    public UpdateSecuritySettingsValidator()
    {
        RuleFor(r => r.Version).Version();
        RuleFor(r => r.Reason).Text(500);
        RuleFor(r => r.Value).NotNull().WithMessage("Cần nhập cấu hình");
        // Ranges only: whether the two IP limits fit together depends on the stored values when one is left out.
        RuleFor(r => r.Value.Over(Defaults)).SetValidator(new SecurityPolicyValidator())
            .OverridePropertyName(nameof(UpdateSecuritySettingsRequest.Value)).When(r => r.Value is not null);
    }
}
