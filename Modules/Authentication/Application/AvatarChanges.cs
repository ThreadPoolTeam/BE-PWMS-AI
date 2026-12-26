using Microsoft.Extensions.Logging;
using Pwms.Persistence;

namespace Authentication.Application;

internal sealed class AvatarChanges(IIdentityAccounts accounts, IFileStorage storage, IUnitOfWork unit,
    IIdentityAudit audit, TimeProvider clock, ILogger<AvatarChanges> logger)
{
    public Task<string?> SetKey(string? newKey, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var user = await accounts.RequireActor(actor, now, token);
            var previous = user.AvatarKey;
            if (previous is null && newKey is null) return null;

            user.AvatarKey = newKey;
            user.Touch(now);
            await accounts.Save(token);
            await audit.Write(actor, newKey is null ? "AVATAR_DELETED" : "AVATAR_CHANGED", "USER", user.Id, token,
                new { hasAvatar = previous is not null }, new { hasAvatar = newKey is not null });
            return previous;
        }, ct);

    public void Cleanup(string? key)
    {
        if (key is null) return;
        try { storage.Delete(key); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not remove an unreferenced avatar file ({ErrorType}).", ex.GetType().Name);
        }
    }
}
