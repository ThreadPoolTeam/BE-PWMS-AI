using FluentValidation;

namespace Authentication.Application.Features.CloneRole;

public sealed record CloneRoleRequest(Guid SourceRoleId, string Code, string Name, string? Description);

public interface ICloneRole
{
    Task<RoleView> Execute(CloneRoleRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class CloneRoleValidator : AbstractValidator<CloneRoleRequest>
{
    public CloneRoleValidator()
    {
        RuleFor(r => r.SourceRoleId).NotEmpty().WithMessage("Cần chọn vai trò nguồn");
        RuleFor(r => r.Code).Identifier(64);
        RuleFor(r => r.Name).Text(100);
        RuleFor(r => r.Description).Text(500, required: false);
    }
}
