using FluentValidation;

namespace Authentication.Application.Features.ImportUsers;

public sealed record ImportQuery(bool DryRun = true);
public sealed record ImportCandidate(string EmployeeCode, string FullName, string UserName, string Email,
    string? PhoneNumber, string Department, string Roles);

internal sealed class ImportCandidateValidator : AbstractValidator<ImportCandidate>
{
    public ImportCandidateValidator()
    {
        RuleFor(r => r.EmployeeCode).Identifier(32);
        RuleFor(r => r.FullName).Text(150);
        RuleFor(r => r.UserName).Identifier(64);
        RuleFor(r => r.Email).Email();
        RuleFor(r => r.PhoneNumber).Phone();
        RuleFor(r => r.Department).Text(100);
        RuleFor(r => r.Roles).Text(2048);
    }
}

public sealed record ImportIssue(int Row, string Column, string Code, string Message);
public sealed record ImportPreview(string EmployeeCode, string FullName, string UserName, string Email);
public sealed record UserImportResponse(Guid? Id, int Total, ImportPreview[] Users);

public interface IImportUsers
{
    Task<UserImportResponse> Execute(Stream file, string fileName, long length, bool dryRun, OperationContext actor,
        CancellationToken ct);
}
