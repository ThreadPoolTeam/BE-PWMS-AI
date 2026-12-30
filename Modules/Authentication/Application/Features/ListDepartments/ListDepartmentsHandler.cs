namespace Authentication.Application.Features.ListDepartments;

/// <summary>Departments are plain text on each account for now. Only this feature changes once they get a table.</summary>
internal sealed class ListDepartmentsHandler(IUserDirectory directory) : IListDepartments
{
    public Task<DepartmentView[]> Execute(CancellationToken ct) => directory.ListDepartments(ct);
}
