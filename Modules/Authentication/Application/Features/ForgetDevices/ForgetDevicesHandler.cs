using Pwms.Persistence;

namespace Authentication.Application.Features.ForgetDevices;

internal sealed class ForgetDevicesHandler(IIdentityAccounts accounts, ITwoStepStore store, IIdentityAudit audit,
    IUnitOfWork unit, TimeProvider clock) : IForgetDevices
{
    public Task Execute(Guid? id, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var user = await accounts.RequireActor(actor, clock.GetUtcNow(), token);
            var count = await store.ForgetDevices(user.Id, id, token);
            if (count == 0) return id is null ? false : throw Errors.NotFound();
            await audit.Write(actor, "TRUSTED_DEVICE_REMOVED", "USER", user.Id, token, after: new { devices = count });
            return true;
        }, ct);
}
