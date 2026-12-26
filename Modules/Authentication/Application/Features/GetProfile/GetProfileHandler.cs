namespace Authentication.Application.Features.GetProfile;

internal sealed class GetProfileHandler(IUserDirectory directory, IIdentityAccounts accounts) : IGetProfile
{
    public async Task<UserView> Execute(OperationContext actor, CancellationToken ct)
    {
        var id = actor.UserId!.Value;
        var view = await directory.Get(id, ct);
        return view with { Permissions = await accounts.UserPermissions(id, ct), EmailConfirmed = actor.EmailVerified };
    }
}
