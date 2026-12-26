using Authentication.Domain;

namespace Authentication.Application.Features.ImportUsers;

internal sealed record SheetRow(int Number, ImportCandidate Candidate);
internal sealed record SheetContents(SheetRow[] Rows, List<ImportIssue> Issues);

internal interface IImportWorkbook
{
    Task<SheetContents> Read(Stream file, string fileName, long length, CancellationToken ct);
    byte[] Template(IEnumerable<(string Code, string Name)> roles);
}

internal sealed record ImportRole(Guid Id, string Code, string Name, string[] Permissions);
internal sealed record ExistingIdentity(string EmployeeCode, string UserName, string Email);
internal sealed record InvitationStatus(string Status, int Attempts, string EmployeeCode, string FullName);

internal interface IUserImportData
{
    Task<ImportRole[]> ReadActiveRoles(CancellationToken ct);
    Task<ExistingIdentity[]> FindExisting(string[] codes, string[] names, string[] emails, CancellationToken ct);
    Task<UserImport?> Find(Guid id, CancellationToken ct);
    Task<InvitationStatus[]> InvitationsFor(Guid id, CancellationToken ct);
    void Add(UserImport batch);
}
