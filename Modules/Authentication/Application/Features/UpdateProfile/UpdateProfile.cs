using FluentValidation;

namespace Authentication.Application.Features.UpdateProfile;

public sealed record UpdateProfileRequest(int Version, string? PhoneNumber);

public interface IUpdateProfile
{
    Task<UserView> Execute(UpdateProfileRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class UpdateProfileValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileValidator()
    {
        RuleFor(r => r.Version).Version();
        RuleFor(r => r.PhoneNumber).Phone();
    }
}
