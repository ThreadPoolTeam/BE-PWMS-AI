using Authentication.Application;
using Authentication.Application.Features.ListUsers;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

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
            user.EmailConfirmed, invitation == null ? null : invitation.Status);

    public async Task<PageResult<UserView>> Search(UserFilter filter, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking();
        if (filter.IsActive is { } active) query = query.Where(u => u.IsActive == active);
        if (filter.IsActivated is { } activated) query = query.Where(u => u.ActivatedAt != null == activated);
        if (filter.IsLocked is { } locked)
        {
            var now = clock.GetUtcNow();
            query = query.Where(u => (u.LockoutEnd != null && u.LockoutEnd > now) == locked);
        }

        if (!string.IsNullOrWhiteSpace(filter.Department))
        {
            var department = queries.NormalizeName(filter.Department);
            query = query.Where(u => u.Department.ToUpper().Contains(department));
        }

        if (filter.RoleId is { } role)
            query = query.Where(u => db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == role));
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = queries.NormalizeName(filter.Search);
            query = query.Where(u => u.NormalizedEmail!.Contains(search) ||
                u.NormalizedEmployeeCode.Contains(search) || u.FullName.ToUpper().Contains(search));
        }

        var items = await Views(query.OrderBy(u => u.EmployeeCode).ThenBy(u => u.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)).ToArrayAsync(ct);
        return new PageResult<UserView>(items, await query.CountAsync(ct), filter.Page, filter.PageSize);
    }

    public Task<UserView> Get(Guid id, CancellationToken ct) => Get(Views(db.Users.Where(u => u.Id == id)), ct);

    private static async Task<UserView> Get(IQueryable<UserView> source, CancellationToken ct) =>
        await source.SingleOrDefaultAsync(ct) ?? throw Errors.NotFound();

    public User New(string email, string employeeCode, string fullName, string department,
        string? phoneNumber, bool isActive, DateTimeOffset now)
    {
        var user = new User { Id = Guid.CreateVersion7(), EmployeeCode = employeeCode.Trim(),
            NormalizedEmployeeCode = queries.NormalizeName(employeeCode), FullName = fullName.Trim(),
            Department = department.Trim(), Email = email.Trim(), NormalizedEmail = queries.NormalizeEmail(email),
            PhoneNumber = RequestRules.Optional(phoneNumber), PasswordHash = string.Empty, IsActive = isActive,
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
        if (errors.Count > 0)
            throw new BuildingBlocks.Exceptions.AppException(409, ApiCodes.Duplicate, "Thông tin định danh đã tồn tại", errors);
    }


}
