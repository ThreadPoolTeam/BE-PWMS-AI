using Authentication.Application;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;
using Authentication.Application.Features.GetProfile;
using Authentication.Application.Features.UpdateProfile;
using Authentication.Application.Features.ChangePassword;
using Authentication.Application.Features.ListSessions;
using Authentication.Application.Features.RevokeSession;

namespace Authentication.Infrastructure;

internal sealed class ProfileHandler(IdentityDbContext db, IUnitOfWork unit, IdentityQueries queries,
    UserDirectory directory, IdentityAudit audit, Sessions sessions, Passwords passwords, OtpCodes codes, TimeProvider clock)
    : IGetProfile, IUpdateProfile, IChangePassword, IListSessions, IRevokeSession
{
    public async Task<UserView> Execute(OperationContext actor, CancellationToken ct)
    {
        var id = actor.UserId!.Value;
        var view = await directory.Get(id, ct);
        return view with { Permissions = await queries.UserPermissions(id, ct), EmailConfirmed = actor.EmailVerified };
    }

    public Task<UserView> Execute(UpdateProfileRequest request, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var user = await queries.RequireActor(actor, now, token);
            if (user.Version != request.Version) throw Errors.StaleVersion();
            var changed = user.PhoneNumber != RequestRules.Optional(request.PhoneNumber);
            var before = new { hasPhone = user.PhoneNumber is not null };
            user.PhoneNumber = RequestRules.Optional(request.PhoneNumber);
            user.Touch(now);
            await db.SaveChangesAsync(token);
            await audit.Write(actor, "PROFILE_UPDATED", "USER", user.Id, token,
                before, new { hasPhone = user.PhoneNumber is not null, changed });
            return await directory.Get(user.Id, token);
        }, ct);

    public async Task Execute(ChangePasswordRequest request, OperationContext actor, CancellationToken ct)
    {
        var changed = await unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var user = await queries.RequireActor(actor, now, token);

            var policy = await queries.Policy(token);
            var current = await db.Sessions.SingleAsync(s => s.Id == actor.SessionId, token);
            if (!current.IsEmailVerified(user))
                throw new AppException(403, IdentityCodes.EmailVerificationRequired, "Cần xác thực email");
            if (passwords.Verify(user, user.PasswordHash!, request.CurrentPassword) == PasswordVerificationResult.Failed)
            {
                current.FailedPasswordChangeTimes = [.. current.FailedPasswordChangeTimes.Where(t => t > now.AddMinutes(-15)), now];
                if (current.FailedPasswordChangeTimes.Length >= 5)
                {
                    current.Revoke(now, "PASSWORD_CHANGE_FAILURE_LIMIT");
                    await codes.Invalidate(user.Id, now, token);
                    await passwords.InvalidateResetTokens(user.Id, now, token);
                    await audit.Write(actor, "SESSION_REVOKED", "SESSION", current.Id, token,
                        after: new { current.RevokedAt }, reason: "PASSWORD_CHANGE_FAILURE_LIMIT");
                }
                await db.SaveChangesAsync(token);
                await audit.Write(actor, "PASSWORD_CHANGED", "USER", user.Id, token,
                    succeeded: false, reason: IdentityCodes.InvalidCurrentPassword);
                return false;
            }

            current.FailedPasswordChangeTimes = [];
            var before = new { user.MustChangePassword };
            await passwords.Change(user, request.NewPassword, request.ConfirmPassword, policy, now, token);
            user.Touch(now);
            await sessions.Revoke(user.Id, now, "PASSWORD_CHANGED", token, actor.SessionId);
            await db.SaveChangesAsync(token);
            await audit.Write(actor, "PASSWORD_CHANGED", "USER", user.Id, token, before, new { user.MustChangePassword });
            return true;
        }, ct);
        if (!changed) throw new AppException(422, IdentityCodes.InvalidCurrentPassword, "Mật khẩu hiện tại không đúng",
            new Dictionary<string, string[]> { ["currentPassword"] = ["Mật khẩu hiện tại không đúng"] });
    }

    public async Task<PageResult<SessionView>> Execute(int page, int pageSize, OperationContext actor, CancellationToken ct)
    {

        var query = db.Sessions.AsNoTracking().Where(s => s.UserId == actor.UserId);
        var items = await query.OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(s => new SessionView(s.Id, s.CreatedAt, s.ExpiresAt,
                db.RefreshTokens.Where(t => t.SessionId == s.Id && t.UsedAt == null)
                    .Select(t => (DateTimeOffset?)t.ExpiresAt).Max(),
                s.RevokedAt, s.Ip, s.UserAgent, s.Id == actor.SessionId)).ToArrayAsync(ct);
        return new PageResult<SessionView>(items, await query.CountAsync(ct), page, pageSize);
    }

    public Task Execute(Guid id, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            await queries.RequireActor(actor, now, token);
            var session = await db.Sessions.SingleOrDefaultAsync(s => s.Id == id && s.UserId == actor.UserId, token)
                ?? throw Errors.NotFound();
            if (session.RevokedAt is not null) return false;
            session.Revoke(now, "PROFILE_SESSION_REVOCATION");
            await codes.Invalidate(session.UserId, now, token);
            await passwords.InvalidateResetTokens(session.UserId, now, token);
            await db.SaveChangesAsync(token);
            await audit.Write(actor, "SESSION_REVOKED", "SESSION", id, token, after: new { session.RevokedAt });
            return true;
        }, ct);
}
