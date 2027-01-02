using Pwms.Persistence;

namespace Authentication.Application.Features.UpdateProfile;

internal sealed class UpdateProfileHandler(IIdentityAccounts accounts, IUserDirectory directory, IUnitOfWork unit,
    IIdentityAudit audit, TimeProvider clock) : IUpdateProfile
{
    public Task<UserView> Execute(UpdateProfileRequest request, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var user = await accounts.RequireActor(actor, now, token);
            if (user.Version != request.Version) throw Errors.StaleVersion();
            var phoneNumber = RequestRules.StoredPhone(request.PhoneNumber);
            var changed = user.PhoneNumber != phoneNumber;
            var before = new { hasPhone = user.PhoneNumber is not null };
            user.PhoneNumber = phoneNumber;
            await directory.CheckDuplicateIdentifiers(user, token);
            user.Touch(now);
            await accounts.Save(token);
            await audit.Write(actor, "PROFILE_UPDATED", "USER", user.Id, token,
                before, new { hasPhone = user.PhoneNumber is not null, changed });
            return await directory.Get(user.Id, token);
        }, ct);
}
