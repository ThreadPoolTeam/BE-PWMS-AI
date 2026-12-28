using FluentValidation;

namespace Authentication.Application.Features.AssignUserRoles;

public sealed record AssignUserRolesRequest(int Version, Guid[] RoleIds, string Reason);

public interface IAssignUserRoles
{
    Task<UserView> Execute(Guid id, AssignUserRolesRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class AssignUserRolesValidator : AbstractValidator<AssignUserRolesRequest>
{
    public AssignUserRolesValidator()
    {
        RuleFor(r => r.Version).Version();
        RuleFor(r => r.RoleIds).Ids(required: true);
        RuleFor(r => r.Reason).Text(500);
    }
}
