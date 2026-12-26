using Authentication.Application.Features.ListUsers;
using Authentication.Domain;

namespace Authentication.Application;

internal interface IUserDirectory
{
    Task<UserView> Get(Guid id, CancellationToken ct);
    Task<PageResult<UserView>> Search(UserFilter filter, CancellationToken ct);
    User New(string userName, string email, string employeeCode, string fullName, string department,
        string? phoneNumber, bool isActive, DateTimeOffset now);
    Task CheckDuplicateIdentifiers(User user, CancellationToken ct);
}

internal static class UserAuditSnapshot
{
    public static object Capture(User user) => new
    {
        user.EmployeeCode, user.UserName, user.FullName, user.Department, user.IsActive, user.MustChangePassword,
        user.EmailConfirmed, user.Version, user.LockoutEnd, hasAvatar = user.AvatarKey != null,
    };
}
