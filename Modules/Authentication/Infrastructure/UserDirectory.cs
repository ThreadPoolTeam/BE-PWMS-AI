using System.Text.RegularExpressions;
using Authentication.Application;
using Authentication.Application.Features.ListDepartments;
using Authentication.Application.Features.ListUsers;
using Authentication.Application.Features.SummarizeUsers;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class UserDirectory(IdentityDbContext db, IdentityQueries queries, TimeProvider clock) : IUserDirectory
{
    public IQueryable<UserView> Views(IQueryable<User> source) =>
        from user in source.AsNoTracking()
        join invitation in db.Invitations.AsNoTracking() on user.Id equals invitation.UserId into invitations
        from invitation in invitations.DefaultIfEmpty()
        select new UserView(user.Id, user.Email!, user.EmployeeCode, user.FullName,
            user.Department, user.PhoneNumber, user.AvatarKey != null, user.IsActive, user.ActivatedAt != null,
            user.LockoutEnd, user.DeactivationReason, user.Version, user.CreatedAt, user.UpdatedAt,
            (from membership in db.UserRoles
             join role in db.Roles on membership.RoleId equals role.Id
             where membership.UserId == user.Id
             orderby role.Code
             select new AssignedRole(role.Id, role.Code, role.Name!, role.IsActive)).ToArray(),
            user.EmailConfirmed, invitation == null ? null : invitation.Status,
            db.AuthenticatorApps.Any(app => app.UserId == user.Id));

    public async Task<PageResult<UserView>> Search(UserFilter filter, CancellationToken ct)
    {
        var query = Matching(filter.Search, filter.RoleId, filter.Department, filter.Departments);
        if (filter.IsActive is { } active) query = query.Where(u => u.IsActive == active);
        if (filter.IsActivated is { } activated) query = query.Where(u => u.ActivatedAt != null == activated);
        if (filter.IsLocked is { } locked)
        {
            var now = clock.GetUtcNow();
            query = query.Where(u => (u.LockoutEnd != null && u.LockoutEnd > now) == locked);
        }

        var items = await Views(Sorted(query, SortRequest.Parse(filter.Sort)).ThenBy(u => u.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)).ToArrayAsync(ct);
        return new PageResult<UserView>(items, await query.CountAsync(ct), filter.Page, filter.PageSize);
    }

    public async Task<UserSummary> Summarize(UserSummaryFilter filter, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return await Matching(filter.Search, filter.RoleId, filter.Department, filter.Departments)
            .Select(u => new { u.IsActive, Activated = u.ActivatedAt != null,
                Locked = u.LockoutEnd != null && u.LockoutEnd > now })
            .GroupBy(_ => 1)
            .Select(g => new UserSummary(g.Count(), g.Count(u => u.IsActive && !u.Locked && u.Activated),
                g.Count(u => u.IsActive && !u.Locked && !u.Activated), g.Count(u => u.IsActive && u.Locked),
                g.Count(u => !u.IsActive)))
            .SingleOrDefaultAsync(ct) ?? new UserSummary(0, 0, 0, 0, 0);
    }

    public Task<DepartmentView[]> ListDepartments(CancellationToken ct) =>
        db.Users.AsNoTracking().GroupBy(u => u.Department)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderBy(d => EF.Functions.Collate(d.Name, QuerySorting.Vietnamese))
            .Select(d => new DepartmentView(d.Name, d.Count)).ToArrayAsync(ct);

    private IQueryable<User> Matching(string? search, Guid[]? roleIds, string? department, string[]? departments)
    {
        var query = db.Users.AsNoTracking();
        if (roleIds is { Length: > 0 })
            query = query.Where(u => db.UserRoles.Any(r => r.UserId == u.Id && roleIds.Contains(r.RoleId)));
        if (departments is { Length: > 0 }) query = query.Where(u => departments.Contains(u.Department));
        if (!string.IsNullOrWhiteSpace(department))
        {
            var pattern = SearchPattern.IgnoringAccents(department);
            query = query.Where(u => Regex.IsMatch(u.Department, pattern, RegexOptions.IgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var identifier = queries.NormalizeName(search);
            var pattern = SearchPattern.IgnoringAccents(search);
            query = query.Where(u => u.NormalizedEmail!.Contains(identifier) ||
                u.NormalizedEmployeeCode.Contains(identifier) ||
                Regex.IsMatch(u.FullName, pattern, RegexOptions.IgnoreCase));
        }

        return query;
    }

    private static IOrderedQueryable<User> Sorted(IQueryable<User> query, SortRequest sort) => sort.Field switch
    {
        "fullName" => query.OrderBy(u => EF.Functions.Collate(u.FullName, QuerySorting.Vietnamese), sort.Descending),
        "department" => query.OrderBy(u => EF.Functions.Collate(u.Department, QuerySorting.Vietnamese), sort.Descending),
        "createdAt" => query.OrderBy(u => u.CreatedAt, sort.Descending),
        _ => query.OrderBy(u => u.EmployeeCode, sort.Descending),
    };

    public Task<UserView> Get(Guid id, CancellationToken ct) => Get(Views(db.Users.Where(u => u.Id == id)), ct);

    private static async Task<UserView> Get(IQueryable<UserView> source, CancellationToken ct) =>
        await source.SingleOrDefaultAsync(ct) ?? throw Errors.NotFound();

    public User New(string email, string employeeCode, string fullName, string department,
        string? phoneNumber, bool isActive, DateTimeOffset now)
    {
        var user = new User { Id = Guid.CreateVersion7(), EmployeeCode = employeeCode.Trim(),
            NormalizedEmployeeCode = queries.NormalizeName(employeeCode), FullName = RequestRules.CleanText(fullName),
            Department = RequestRules.CleanText(department), Email = email.Trim(), NormalizedEmail = queries.NormalizeEmail(email),
            PhoneNumber = RequestRules.StoredPhone(phoneNumber), PasswordHash = string.Empty, IsActive = isActive,
            CreatedAt = now, UpdatedAt = now };
        db.Users.Add(user);
        return user;
    }

    public async Task CheckDuplicateIdentifiers(User user, CancellationToken ct)
    {
        var matching = await db.Users.AsNoTracking().Where(u => u.Id != user.Id &&
                (u.NormalizedEmail == user.NormalizedEmail || u.NormalizedEmployeeCode == user.NormalizedEmployeeCode))
            .Select(u => new { u.NormalizedEmail, u.NormalizedEmployeeCode }).ToArrayAsync(ct);
        var errors = new Dictionary<string, string[]>();
        if (matching.Any(u => u.NormalizedEmail == user.NormalizedEmail))
            errors["email"] = ["Địa chỉ email đã tồn tại"];
        if (matching.Any(u => u.NormalizedEmployeeCode == user.NormalizedEmployeeCode))
            errors["employeeCode"] = ["Mã nhân viên đã tồn tại"];
        // Accounts that shared a number before this rule can still change everything else.
        var entry = db.Entry(user);
        var phoneChanged = entry.State == EntityState.Added || entry.Property(u => u.PhoneNumber).OriginalValue != user.PhoneNumber;
        if (phoneChanged && user.PhoneNumber is { } phone && (await TakenPhones([phone], user.Id, ct)).Length > 0)
            errors["phoneNumber"] = ["Số điện thoại đã được dùng cho tài khoản khác"];
        if (errors.Count > 0)
            throw new BuildingBlocks.Exceptions.AppException(409, ApiCodes.Duplicate, "Thông tin định danh đã tồn tại", errors);
    }

    public async Task<string[]> TakenPhones(string[] phones, Guid? owner, CancellationToken ct)
    {
        // Sorted, so two transactions that need the same numbers never wait for each other.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT pg_advisory_xact_lock(hashtextextended(phone, 71049005))
            FROM (SELECT DISTINCT phone FROM unnest({phones}) AS phone ORDER BY phone) AS sorted
            """, ct);
        return await db.Users.AsNoTracking().Where(u => u.Id != owner && phones.Contains(u.PhoneNumber!))
            .Select(u => u.PhoneNumber!).Distinct().ToArrayAsync(ct);
    }
}
