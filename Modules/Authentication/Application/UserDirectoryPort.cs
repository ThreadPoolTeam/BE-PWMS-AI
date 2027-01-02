using Authentication.Application.Features.ListDepartments;
using Authentication.Application.Features.ListUsers;
using Authentication.Application.Features.SummarizeUsers;
using Authentication.Domain;

namespace Authentication.Application;

internal interface IUserDirectory
{
    Task<UserView> Get(Guid id, CancellationToken ct);
    Task<PageResult<UserView>> Search(UserFilter filter, CancellationToken ct);
    Task<UserSummary> Summarize(UserSummaryFilter filter, CancellationToken ct);
    Task<DepartmentView[]> ListDepartments(CancellationToken ct);
    User New(string email, string employeeCode, string fullName, string department,
        string? phoneNumber, bool isActive, DateTimeOffset now);
    Task CheckDuplicateIdentifiers(User user, CancellationToken ct);

    /// <summary>Which of these numbers another account has. Nobody else can take one of them until the transaction ends.</summary>
    Task<string[]> TakenPhones(string[] phones, Guid? owner, CancellationToken ct);
}

internal static class UserAuditSnapshot
{
    public static object Capture(User user) => new
    {
        user.EmployeeCode, user.FullName, user.Department, user.IsActive, user.IsActivated,
        user.EmailConfirmed, user.Version, user.LockoutEnd, hasAvatar = user.AvatarKey != null,
    };
}
