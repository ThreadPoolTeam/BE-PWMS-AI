namespace Authentication.Application.Features.GetUserImport;

public sealed record FailedInvitation(string EmployeeCode, string FullName, int Attempts);
public sealed record UserImportStatus(Guid Id, int Total, int Sent, int Pending, int Failed, FailedInvitation[] FailedUsers);

public interface IGetUserImport
{
    Task<UserImportStatus> Execute(Guid id, OperationContext actor, CancellationToken ct);
}
