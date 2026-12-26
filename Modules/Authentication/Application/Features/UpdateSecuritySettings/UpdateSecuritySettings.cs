using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.UpdateSecuritySettings;

public sealed record UpdateSecuritySettingsRequest(int Version, SecurityPolicy Value, string Reason);

public interface IUpdateSecuritySettings
{
    Task<SettingView> Execute(UpdateSecuritySettingsRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class UpdateSecuritySettingsValidator : AbstractValidator<UpdateSecuritySettingsRequest>
{
    public UpdateSecuritySettingsValidator()
    {
        RuleFor(r => r.Version).Version();
        RuleFor(r => r.Reason).Text(500);
        RuleFor(r => r.Value).NotNull().WithMessage("Cần nhập cấu hình").SetValidator(new SecurityPolicyValidator());
    }
}
