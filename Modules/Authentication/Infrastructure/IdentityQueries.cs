using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Authentication.Infrastructure;

internal sealed class IdentityQueries(IdentityDbContext db, ILookupNormalizer normalizer)
{
    private const long AdministrationLock = 71049001;
    public const string SecurityKey = "security";

    public Task LockAdministration(CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AdministrationLock})", ct);

    public Task<User?> LockUser(Guid userId, CancellationToken ct) => db.Users
        .FromSqlInterpolated($"SELECT * FROM iam.users WHERE id = {userId} FOR UPDATE")
        .SingleOrDefaultAsync(ct);

    public Task<User?> LockUserByName(string name, CancellationToken ct) => db.Users
        .FromSqlInterpolated($"SELECT * FROM iam.users WHERE normalized_user_name = {name} FOR UPDATE")
        .SingleOrDefaultAsync(ct);

    public Task<string[]> UserPermissions(Guid userId, CancellationToken ct, bool includeInactive = false) =>
        (from membership in db.UserRoles
         join role in db.Roles.Where(r => includeInactive || r.IsActive) on membership.RoleId equals role.Id
         join grant in db.RolePermissions on role.Id equals grant.RoleId
         join permission in db.Permissions on grant.PermissionId equals permission.Id
         where membership.UserId == userId
         select permission.Code).Distinct().OrderBy(code => code).ToArrayAsync(ct);

    public Task<bool> HasAdministrator(CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT membership.user_id FROM iam.user_roles membership
                JOIN iam.users owner ON owner.id = membership.user_id AND owner.is_active
                    AND owner.email_confirmed AND NOT owner.must_change_password
                JOIN iam.roles role ON role.id = membership.role_id AND role.is_active
                JOIN iam.role_permissions grant_row ON grant_row.role_id = role.id
                JOIN iam.permissions permission ON permission.id = grant_row.permission_id
                WHERE permission.code IN ({Access.UserManage}, {Access.RoleManage})
                GROUP BY membership.user_id
                HAVING count(DISTINCT permission.code) = 2
            ) AS "Value"
            """).SingleAsync(ct);
    public async Task<User> RequireActor(OperationContext actor, DateTimeOffset now, CancellationToken ct)
    {
        var user = actor.UserId is { } id ? await LockUser(id, ct) : null;
        if (user is null || !user.IsActive || actor.SessionId is not { } sessionId ||
            !await db.Sessions.AnyAsync(s => s.Id == sessionId && s.UserId == user.Id &&
                s.RevokedAt == null && s.ExpiresAt > now &&
                db.RefreshTokens.Any(t => t.SessionId == s.Id && t.UsedAt == null && t.ExpiresAt > now), ct))
            throw Errors.Forbidden();
        return user;
    }

    public Task<Setting> CurrentSetting(CancellationToken ct) => db.Settings.AsNoTracking()
        .Where(s => s.Key == SecurityKey).OrderByDescending(s => s.Version).FirstAsync(ct);

    public async Task<SecurityPolicy> Policy(CancellationToken ct) => ReadPolicy(await CurrentSetting(ct));

    public static SecurityPolicy ReadPolicy(Setting setting) =>
        JsonSerializer.Deserialize<SecurityPolicy>(setting.ValueJson, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("Security settings are empty.");

    public string NormalizeName(string value) => normalizer.NormalizeName(value.Trim())!;
    public string NormalizeEmail(string value) => normalizer.NormalizeEmail(value.Trim())!;


}
