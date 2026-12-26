using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;
using Authentication.Application.Features.ListUsers;
using Authentication.Application.Features.GetUser;
using Authentication.Application.Features.CreateUser;
using Authentication.Application.Features.UpdateUser;
using Authentication.Application.Features.AssignUserRoles;
using Authentication.Application.Features.DeactivateUser;
using Authentication.Application.Features.ActivateUser;
using Authentication.Application.Features.UnlockUser;
using Authentication.Application.Features.AdminResetPassword;
using Authentication.Application.Features.RevokeUserSessions;
using Authentication.Application.Features.ResendInvitation;

namespace Authentication.Infrastructure;

internal sealed class UserAdministration(IdentityDbContext db, IUnitOfWork unit, IdentityQueries queries,
    UserDirectory directory, AdminGuard guard, Passwords passwords, Sessions sessions, Invitations invitations,
    OtpCodes codes, IdentityAudit audit, TimeProvider clock)
    : IListUsers, IGetUser, ICreateUser, IUpdateUser, IAssignUserRoles, IDeactivateUser, IActivateUser,
      IUnlockUser, IAdminResetPassword, IRevokeUserSessions, IResendInvitation
{
    public async Task<PageResult<UserView>> Execute(UserFilter filter, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking();
        if (filter.IsActive is { } active) query = query.Where(u => u.IsActive == active);
        if (filter.RoleId is { } role)
            query = query.Where(u => db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == role));
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = queries.NormalizeName(filter.Search);
            query = query.Where(u => u.NormalizedUserName!.Contains(search) || u.NormalizedEmail!.Contains(search) ||
                u.NormalizedEmployeeCode.Contains(search) || u.FullName.ToUpper().Contains(search));
        }

        var items = await directory.Views(query.OrderBy(u => u.EmployeeCode).ThenBy(u => u.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)).ToArrayAsync(ct);
        return new PageResult<UserView>(items, await query.CountAsync(ct), filter.Page, filter.PageSize);
    }

    public Task<UserView> Execute(Guid id, CancellationToken ct) => directory.Get(id, ct);

    public Task<UserView> Execute(CreateUserRequest request, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.UserManage, token);
            await guard.CheckRoles(request.RoleIds, grants, token);
            var user = directory.New(request.UserName, request.Email, request.EmployeeCode, request.FullName,
                request.Department, request.PhoneNumber, request.IsActive, clock.GetUtcNow());
            await directory.CheckDuplicateIdentifiers(user, token);
            db.UserRoles.AddRange(request.RoleIds.Select(roleId => new UserRole(user.Id, roleId)));
            await db.SaveChangesAsync(token);
            if (user.IsActive) await invitations.Enqueue(user, null, actor, token);
            await audit.Write(actor, "USER_CREATED", "USER", user.Id, token,
                after: new { user = UserDirectory.Snapshot(user), request.RoleIds });
            return await directory.Get(user.Id, token);
        }, ct);

    public Task<UserView> Execute(Guid id, UpdateUserRequest request, OperationContext actor, CancellationToken ct) =>
        Mutate(id, request.Version, actor, "USER_UPDATED", null, async (user, _, now, token) =>
        {
            var priorEmail = user.Email;
            var priorPhone = user.PhoneNumber;
            var fieldChanges = new List<string>();
            if (priorEmail != request.Email.Trim()) fieldChanges.Add("email");
            if (priorPhone != RequestRules.Optional(request.PhoneNumber)) fieldChanges.Add("phoneNumber");
            if (user.EmployeeCode != request.EmployeeCode.Trim()) fieldChanges.Add("employeeCode");
            if (user.FullName != request.FullName.Trim()) fieldChanges.Add("fullName");
            if (user.Department != request.Department.Trim()) fieldChanges.Add("department");
            var normalizedEmail = queries.NormalizeEmail(request.Email);
            var emailChanged = user.NormalizedEmail != normalizedEmail;
            user.Email = request.Email.Trim();
            user.NormalizedEmail = normalizedEmail;
            user.EmployeeCode = request.EmployeeCode.Trim();
            user.NormalizedEmployeeCode = queries.NormalizeName(request.EmployeeCode);
            user.FullName = request.FullName.Trim();
            user.Department = request.Department.Trim();
            user.PhoneNumber = RequestRules.Optional(request.PhoneNumber);
            await directory.CheckDuplicateIdentifiers(user, token);
            var contactChanges = new
            {
                fields = fieldChanges,
                before = new { email = MaskEmail(priorEmail), phoneNumber = MaskPhone(priorPhone) },
                after = new { email = MaskEmail(user.Email), phoneNumber = MaskPhone(user.PhoneNumber) },
            };
            if (!emailChanged) return contactChanges;

            user.EmailConfirmed = false;
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await codes.Invalidate(user.Id, now, token);
            await sessions.Revoke(user.Id, now, "EMAIL_CHANGED", token);
            if (user.MustChangePassword)
            {
                await invitations.InvalidateTemporaryPassword(user, now, token);
                if (user.IsActive) await invitations.Enqueue(user, null, actor, token, replacesEmail: true);
            }
            return contactChanges;
        }, ct);

    public Task<UserView> Execute(Guid id, AssignUserRolesRequest request, OperationContext actor, CancellationToken ct) =>
        Mutate(id, request.Version, actor, "USER_ROLES_CHANGED", null, async (user, grants, _, token) =>
        {
            await guard.CheckRoles(request.RoleIds, grants, token);
            var prior = await db.UserRoles.Where(r => r.UserId == user.Id).ToArrayAsync(token);
            db.UserRoles.RemoveRange(prior.Where(r => !request.RoleIds.Contains(r.RoleId)));
            db.UserRoles.AddRange(request.RoleIds.Except(prior.Select(r => r.RoleId)).Select(r => new UserRole(user.Id, r)));
            return new { beforeRoleIds = prior.Select(r => r.RoleId), afterRoleIds = request.RoleIds };
        }, ct);

    Task<UserView> IDeactivateUser.Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        Mutate(id, request.Version, actor, "USER_DEACTIVATED", request.Reason, async (user, _, now, token) =>
        {
            if (id == actor.UserId) throw new AppException(409, IdentityCodes.SelfDeactivation, "Bạn không thể tự ngưng tài khoản");
            user.IsActive = false;
            user.DeactivationReason = request.Reason.Trim();
            await invitations.CancelPending(user.Id, token);
            await sessions.Revoke(user.Id, now, "USER_DEACTIVATED", token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await codes.Invalidate(user.Id, now, token);
            return null;
        }, ct);

    Task<UserView> IActivateUser.Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        Mutate(id, request.Version, actor, "USER_ACTIVATED", request.Reason, async (user, _, _, token) =>
        {
            user.IsActive = true;
            user.DeactivationReason = null;
            if (user.MustChangePassword && string.IsNullOrEmpty(user.PasswordHash))
                await invitations.Enqueue(user, null, actor, token, replacesEmail: user.ActivatedAt is not null);
            return null;
        }, ct);

    Task<UserView> IUnlockUser.Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        Mutate(id, request.Version, actor, "USER_UNLOCKED", request.Reason, (user, _, _, _) =>
        {
            user.ClearLockout();
            return Task.FromResult<object?>(null);
        }, ct);

    async Task<TemporaryPasswordResponse> IAdminResetPassword.Execute(Guid id, ReasonedChange request,
        OperationContext actor, CancellationToken ct)
    {
        string? password = null;
        var view = await Mutate(id, request.Version, actor, "ADMIN_PASSWORD_RESET", request.Reason,
            async (user, _, now, token) =>
            {
                password = passwords.IssueTemporary(user, now);
                await passwords.InvalidateResetTokens(user.Id, now, token);
                await codes.Invalidate(user.Id, now, token);
                await invitations.CancelPending(user.Id, token);
                await sessions.Revoke(user.Id, now, "ADMIN_PASSWORD_RESET", token);
                return null;
            }, ct);
        return new TemporaryPasswordResponse(view, password!);
    }

    async Task IRevokeUserSessions.Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        await Mutate(id, request.Version, actor, "USER_SESSIONS_REVOKED", request.Reason, async (user, _, now, token) =>
        {
            await codes.Invalidate(user.Id, now, token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            return new { sessions = await sessions.Revoke(user.Id, now, "ADMIN_SESSION_REVOCATION", token) };
        }, ct);

    async Task IResendInvitation.Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        await Mutate(id, request.Version, actor, "INVITATION_RESENT", request.Reason, async (user, _, now, token) =>
        {
            if (!user.IsActive || user.ActivatedAt is not null)
                throw new AppException(409, IdentityCodes.InvitationUnavailable, "Không thể gửi lại thư mời cho tài khoản này");
            if (await db.Invitations.AnyAsync(i => i.UserId == user.Id && i.QueuedAt > now.AddSeconds(-60), token))
                throw new AppException(429, ApiCodes.TooManyRequests, "Vui lòng chờ 60 giây trước khi gửi lại thư mời");
            await codes.Invalidate(user.Id, now, token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await invitations.Enqueue(user, null, actor, token);
            return null;
        }, ct);

    private static string? MaskEmail(string? email) =>
        email is { Length: > 0 } ? $"{email[0]}***@{email[(email.LastIndexOf('@') + 1)..]}" : null;

    private static string? MaskPhone(string? phone) =>
        phone is { Length: > 4 } ? "***" + phone[^4..] : phone is null ? null : "***";

    private Task<UserView> Mutate(Guid id, int version, OperationContext actor, string action, string? reason,
        Func<User, HashSet<string>, DateTimeOffset, CancellationToken, Task<object?>> update, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.UserManage, token);
            var user = await guard.TargetUser(id, version, grants, token);
            var before = UserDirectory.Snapshot(user);
            var now = clock.GetUtcNow();
            var change = await update(user, grants, now, token);
            user.Touch(now);
            await db.SaveChangesAsync(token);
            await guard.RequireAdministrator(token);
            await audit.Write(actor, action, "USER", user.Id, token, before,
                new { user = UserDirectory.Snapshot(user), change }, reason?.Trim());
            return await directory.Get(user.Id, token);
        }, ct);
}
