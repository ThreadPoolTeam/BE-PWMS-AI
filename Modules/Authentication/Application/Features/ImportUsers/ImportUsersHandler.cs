using Authentication.Domain;
using Pwms.Persistence;

namespace Authentication.Application.Features.ImportUsers;

internal sealed class ImportUsersHandler(IUserImportData data, IUnitOfWork unit, IIdentityAccounts identity,
    IUserDirectory directory, IUserMemberships memberships, IAccountInvitations invitations, IAdminGuard guard,
    IIdentityAudit audit, IImportWorkbook workbook, AdministratorChanges administrators, TimeProvider clock) : IImportUsers
{
    public async Task<UserImportResponse> Execute(Stream file, string fileName, long length, bool dryRun,
        OperationContext actor, CancellationToken ct)
    {
        var sheet = await workbook.Read(file, fileName, length, ct);
        return await unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.UserManage, token);
            var roles = (await data.ReadActiveRoles(token)).ToDictionary(role => role.Code, StringComparer.Ordinal);
            var accounts = sheet.Rows.Select(row => Normalize(row, roles, grants, sheet.Issues)).ToArray();
            await CheckDuplicates(accounts, sheet.Issues, token);
            if (sheet.Issues.Count > 0) throw new ImportRowsException(sheet.Issues);

            var preview = accounts.Select(x => new ImportPreview(x.Row.Candidate.EmployeeCode.Trim(), RequestRules.CleanText(x.Row.Candidate.FullName),
                x.Row.Candidate.Email)).ToArray();
            if (dryRun) return new UserImportResponse(null, preview.Length, preview);

            var batch = new UserImport(Guid.CreateVersion7(), actor.UserId!.Value, preview.Length, clock.GetUtcNow());
            data.Add(batch);
            var administratorsBefore = await administrators.Snapshot(token);
            var users = new List<User>(accounts.Length);
            foreach (var entry in accounts)
            {
                var row = entry.Row.Candidate;
                var user = directory.New(row.Email, row.EmployeeCode, row.FullName, row.Department,
                    row.PhoneNumber, true, batch.CreatedAt);
                memberships.Add(user.Id, entry.Roles);
                users.Add(user);
            }

            await identity.Save(token);
            await invitations.EnqueueNewBatch(users, batch.Id, actor, token);
            await audit.WriteImportedUsers(actor, batch.Id, users.Zip(accounts,
                (user, row) => (user.Id, user.EmployeeCode, row.Roles)), token);

            await audit.Write(actor, "USERS_IMPORTED", "USER_IMPORT", batch.Id, token, after: new { batch.Total });
            await administrators.Report(administratorsBefore, actor, token);
            return new UserImportResponse(batch.Id, batch.Total, preview);
        }, ct);
    }

    private NormalizedRow Normalize(SheetRow row, Dictionary<string, ImportRole> roles, HashSet<string> grants, List<ImportIssue> errors)
    {
        var assigned = new List<Guid>();
        foreach (var code in row.Candidate.Roles.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                     .Select(identity.NormalizeName).Distinct())
        {
            if (!roles.TryGetValue(code, out var role))
                errors.Add(new ImportIssue(row.Number, "roles", IdentityCodes.InvalidRole, "Vai trò không tồn tại hoặc đã ngưng"));
            else if (!PermissionSubset.CoversAccount(role.Permissions, grants))
                errors.Add(new ImportIssue(row.Number, "roles", ApiCodes.Forbidden, "Bạn không có quyền cấp vai trò này"));
            else
                assigned.Add(role.Id);
        }
        if (assigned.Count == 0 && !errors.Any(e => e.Row == row.Number && e.Column == "roles"))
            errors.Add(new ImportIssue(row.Number, "roles", IdentityCodes.InvalidRole, "Cần chọn ít nhất một vai trò"));

        return new NormalizedRow(row, identity.NormalizeName(row.Candidate.EmployeeCode),
            identity.NormalizeEmail(row.Candidate.Email), RequestRules.StoredPhone(row.Candidate.PhoneNumber) ?? string.Empty, [.. assigned]);
    }

    private async Task CheckDuplicates(NormalizedRow[] rows, List<ImportIssue> errors, CancellationToken ct)
    {
        var codes = rows.Select(x => x.EmployeeCode).ToArray();
        var emails = rows.Select(x => x.Email).ToArray();
        var existing = await data.FindExisting(codes, emails, ct);
        MarkDuplicates(rows, errors, "employeeCode", x => x.EmployeeCode, existing.Select(u => u.EmployeeCode));
        MarkDuplicates(rows, errors, "email", x => x.Email, existing.Select(u => u.Email));
        var phones = rows.Select(x => x.Phone).Where(phone => phone.Length > 0).ToArray();
        MarkDuplicates(rows, errors, "phoneNumber", x => x.Phone, await directory.TakenPhones(phones, null, ct));
    }

    private static void MarkDuplicates(NormalizedRow[] rows, List<ImportIssue> errors, string column,
        Func<NormalizedRow, string> selector, IEnumerable<string> existing)
    {
        var known = existing.ToHashSet(StringComparer.Ordinal);
        foreach (var group in rows.GroupBy(selector).Where(g => g.Key.Length > 0 && (g.Count() > 1 || known.Contains(g.Key))))
            errors.AddRange(group.Select(x => new ImportIssue(x.Row.Number, column, ApiCodes.Duplicate,
                "Giá trị đã tồn tại trong hệ thống hoặc trùng trong tệp")));
    }

    private sealed record NormalizedRow(SheetRow Row, string EmployeeCode, string Email, string Phone, Guid[] Roles);
}
