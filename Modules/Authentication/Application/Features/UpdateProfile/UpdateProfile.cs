using FluentValidation;

namespace Authentication.Application.Features.UpdateProfile;

public sealed record UpdateProfileRequest(string? PhoneNumber);

public interface IUpdateProfile
{
    Task<UserView> Execute(UpdateProfileRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class UpdateProfileValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileValidator()
    {
        RuleFor(r => r.PhoneNumber).Phone();
    }
}
