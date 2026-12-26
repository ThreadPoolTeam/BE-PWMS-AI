using Authentication.Application.Features.ImportUsers;
using Authentication.Domain;

namespace Authentication.Application.Features.GetUserImport;

internal sealed class GetUserImportHandler(IIdentityAccounts accounts, IUserImportData data) : IGetUserImport
{
    public async Task<UserImportStatus> Execute(Guid id, OperationContext actor, CancellationToken ct)
    {
        var batch = await data.Find(id, ct) ?? throw Errors.NotFound();
        if (batch.CreatedBy != actor.UserId)
        {
            var permissions = await accounts.UserPermissions(actor.UserId!.Value, ct);
            if (!permissions.Contains(Access.UserManage) || !permissions.Contains(Access.RoleManage))
                throw Errors.NotFound();
        }

        var items = await data.InvitationsFor(id, ct);
        var failed = items.Where(x => x.Status == AccountInvitation.Failed)
            .Select(x => new FailedInvitation(x.EmployeeCode, x.FullName, x.Attempts)).ToArray();
        return new UserImportStatus(id, batch.Total, items.Count(x => x.Status == AccountInvitation.Sent),
            items.Count(x => x.Status == AccountInvitation.Pending), failed.Length, failed);
    }
}
