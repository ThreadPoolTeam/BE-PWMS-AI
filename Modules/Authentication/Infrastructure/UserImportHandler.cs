using Authentication.Application;
using Authentication.Application.Features.GetImportTemplate;
using Authentication.Application.Features.GetUserImport;
using Authentication.Application.Features.ImportUsers;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class UserImportHandler(IdentityDbContext db, IUnitOfWork unit, IdentityQueries queries,
    UserDirectory directory, Invitations invitations, AdminGuard guard, IdentityAudit audit, ImportWorkbook workbook,
    TimeProvider clock) : IImportUsers, IGetImportTemplate, IGetUserImport
{
    public async Task<byte[]> Execute(OperationContext actor, CancellationToken ct)
    {
        var grants = (await queries.UserPermissions(actor.UserId!.Value, ct)).ToHashSet(StringComparer.Ordinal);
        var choices = await Roles(grants, ct);
        return ImportWorkbook.Template(choices.Values.Where(r => r.Assignable).Select(r => (r.Code, r.Name)));
    }

    public async Task<UserImportResponse> Execute(Stream file, string fileName, long length, bool dryRun,
        OperationContext actor, CancellationToken ct)
    {
        var sheet = await workbook.Read(file, fileName, length, ct);
        return await unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.UserManage, token);
            var roles = await Roles(grants, token);
            var accounts = sheet.Rows.Select(row => Normalize(row, roles, sheet.Issues)).ToArray();
            await CheckDuplicates(accounts, sheet.Issues, token);
            if (sheet.Issues.Count > 0) throw new ImportRowsException(sheet.Issues);

            var preview = accounts.Select(x => new ImportPreview(x.Row.Candidate.EmployeeCode, x.Row.Candidate.FullName,
                x.Row.Candidate.UserName, x.Row.Candidate.Email)).ToArray();
            if (dryRun) return new UserImportResponse(null, preview.Length, preview);

            var batch = new UserImport(Guid.CreateVersion7(), actor.UserId!.Value, preview.Length, clock.GetUtcNow());
            db.Imports.Add(batch);
            var users = new List<User>(accounts.Length);
            foreach (var entry in accounts)
            {
                var row = entry.Row.Candidate;
                var user = directory.New(row.UserName, row.Email, row.EmployeeCode, row.FullName, row.Department,
                    row.PhoneNumber, true, batch.CreatedAt);
                db.UserRoles.AddRange(entry.Roles.Select(role => new UserRole(user.Id, role)));
                users.Add(user);
            }

            await db.SaveChangesAsync(token);
            await invitations.EnqueueNewBatch(users, batch.Id, actor, token);
            await audit.WriteImportedUsers(actor, batch.Id, users.Zip(accounts,
                (user, row) => (user.Id, user.EmployeeCode, row.Roles)), token);

            await audit.Write(actor, "USERS_IMPORTED", "USER_IMPORT", batch.Id, token, after: new { batch.Total });
            return new UserImportResponse(batch.Id, batch.Total, preview);
        }, ct);
    }

    public async Task<UserImportStatus> Execute(Guid id, OperationContext actor, CancellationToken ct)
    {
        var batch = await db.Imports.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw Errors.NotFound();
        if (batch.CreatedBy != actor.UserId)
        {
            var permissions = await queries.UserPermissions(actor.UserId!.Value, ct);
            if (!permissions.Contains(Access.UserManage) || !permissions.Contains(Access.RoleManage))
                throw Errors.Forbidden();
        }

        var items = await (from invitation in db.Invitations.AsNoTracking()
                           join user in db.Users.AsNoTracking() on invitation.UserId equals user.Id
                           where invitation.ImportId == id
                           orderby user.EmployeeCode
                           select new { invitation.Status, invitation.Attempts, user.EmployeeCode, user.FullName }).ToArrayAsync(ct);
        var failed = items.Where(x => x.Status == AccountInvitation.Failed)
            .Select(x => new FailedInvitation(x.EmployeeCode, x.FullName, x.Attempts)).ToArray();
        return new UserImportStatus(id, batch.Total, items.Count(x => x.Status == AccountInvitation.Sent),
            items.Count(x => x.Status == AccountInvitation.Pending), failed.Length, failed);
    }

    private async Task<Dictionary<string, RoleChoice>> Roles(HashSet<string> grants, CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Code)
            .Select(r => new { r.Id, r.Code, r.Name, permissions =
                (from entry in db.RolePermissions
                 join permission in db.Permissions on entry.PermissionId equals permission.Id
                 where entry.RoleId == r.Id
                 select permission.Code).ToArray() }).ToArrayAsync(ct);
        return roles.ToDictionary(r => r.Code, r => new RoleChoice(r.Id, r.Code, r.Name!, grants.IsSupersetOf(r.permissions)));
    }

    private NormalizedRow Normalize(SheetRow row, Dictionary<string, RoleChoice> roles, List<ImportIssue> errors)
    {
        var assigned = new List<Guid>();
        foreach (var code in row.Candidate.Roles.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                     .Select(queries.NormalizeName).Distinct())
        {
            if (!roles.TryGetValue(code, out var role))
                errors.Add(new ImportIssue(row.Number, "roles", IdentityCodes.InvalidRole, "Vai trò không tồn tại hoặc đã ngưng"));
            else if (!role.Assignable)
                errors.Add(new ImportIssue(row.Number, "roles", ApiCodes.Forbidden, "Bạn không có quyền cấp vai trò này"));
            else
                assigned.Add(role.Id);
        }
        if (assigned.Count == 0 && !errors.Any(e => e.Row == row.Number && e.Column == "roles"))
            errors.Add(new ImportIssue(row.Number, "roles", IdentityCodes.InvalidRole, "Cần chọn ít nhất một vai trò"));

        return new NormalizedRow(row, queries.NormalizeName(row.Candidate.EmployeeCode),
            queries.NormalizeName(row.Candidate.UserName), queries.NormalizeEmail(row.Candidate.Email), [.. assigned]);
    }

    private async Task CheckDuplicates(NormalizedRow[] rows, List<ImportIssue> errors, CancellationToken ct)
    {
        var codes = rows.Select(x => x.EmployeeCode).ToArray();
        var names = rows.Select(x => x.UserName).ToArray();
        var emails = rows.Select(x => x.Email).ToArray();
        var existing = await db.Users.AsNoTracking().Where(u => codes.Contains(u.NormalizedEmployeeCode) ||
                names.Contains(u.NormalizedUserName!) || emails.Contains(u.NormalizedEmail!))
            .Select(u => new { u.NormalizedEmployeeCode, u.NormalizedUserName, u.NormalizedEmail }).ToArrayAsync(ct);
        MarkDuplicates(rows, errors, "employeeCode", x => x.EmployeeCode, existing.Select(u => u.NormalizedEmployeeCode));
        MarkDuplicates(rows, errors, "userName", x => x.UserName, existing.Select(u => u.NormalizedUserName!));
        MarkDuplicates(rows, errors, "email", x => x.Email, existing.Select(u => u.NormalizedEmail!));
    }

    private static void MarkDuplicates(NormalizedRow[] rows, List<ImportIssue> errors, string column,
        Func<NormalizedRow, string> selector, IEnumerable<string> existing)
    {
        var known = existing.ToHashSet(StringComparer.Ordinal);
        foreach (var group in rows.GroupBy(selector).Where(g => g.Key.Length > 0 && (g.Count() > 1 || known.Contains(g.Key))))
            errors.AddRange(group.Select(x => new ImportIssue(x.Row.Number, column, ApiCodes.Duplicate,
                "Giá trị đã tồn tại trong hệ thống hoặc trùng trong tệp")));
    }

    private sealed record RoleChoice(Guid Id, string Code, string Name, bool Assignable);
    private sealed record NormalizedRow(SheetRow Row, string EmployeeCode, string UserName, string Email, Guid[] Roles);
}
