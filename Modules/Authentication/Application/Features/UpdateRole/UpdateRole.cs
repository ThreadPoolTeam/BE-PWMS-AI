using FluentValidation;

namespace Authentication.Application.Features.UpdateRole;

public sealed record UpdateRoleRequest(int Version, string Name, string? Description);

public interface IUpdateRole
{
    Task<RoleView> Execute(Guid id, UpdateRoleRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class UpdateRoleValidator : AbstractValidator<UpdateRoleRequest>
{
    public UpdateRoleValidator()
    {
        RuleFor(r => r.Version).Version();
        RuleFor(r => r.Name).Text(100);
        RuleFor(r => r.Description).Text(500, required: false);
    }
}
