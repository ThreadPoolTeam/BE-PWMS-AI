using Authentication.Application;
using Authentication.Application.Features.ResetPassword;
using Authentication.Infrastructure.Configurations;

using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class ResetPasswordHandler(IdentityDbContext db, IdentityQueries queries, IUnitOfWork unit,
    Passwords passwords, Sessions sessions, IdentityAudit audit, OtpCodes codes,
    TimeProvider clock) : IResetPassword
{
    public async Task Execute(ResetPasswordRequest request, OperationContext actor, CancellationToken ct)
    {

        if (!Secrets.IsToken(request.ResetToken)) throw Errors.InvalidReset();
        var hash = Secrets.HashToken(request.ResetToken);
        await unit.ExecuteAsync(async token =>
        {
            var owner = await db.ResetTokens.AsNoTracking().Where(t => t.Hash == hash)
                .Select(t => (Guid?)t.UserId).SingleOrDefaultAsync(token);
            if (owner is null) throw Errors.InvalidReset();
            var user = await queries.LockUser(owner.Value, token);
            var now = clock.GetUtcNow();
            if (user is not { IsActive: true } || OtpCodes.InvitationExpired(user, now) || !await db.ResetTokens.AnyAsync(t =>
                t.Hash == hash && t.InvalidatedAt == null && t.ExpiresAt > now, token))
                throw Errors.InvalidReset();

            var previous = new { user.MustChangePassword, user.LockoutEnd };
            await passwords.Change(user, request.NewPassword, request.ConfirmPassword, await queries.Policy(token), now, token);
            user.EmailConfirmed = true;
            user.ActivatedAt ??= now;
            await codes.Invalidate(user.Id, now, token);
            user.Touch(now);
            await sessions.Revoke(user.Id, now, "PASSWORD_RESET", token);
            await db.SaveChangesAsync(token);
            await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "PASSWORD_RESET", "USER",
                user.Id, token, previous, new { user.MustChangePassword, user.LockoutEnd });
            return true;
        }, ct);
    }
}
