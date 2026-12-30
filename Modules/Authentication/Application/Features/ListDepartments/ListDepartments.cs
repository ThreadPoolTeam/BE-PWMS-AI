namespace Authentication.Application.Features.ListDepartments;

public sealed record DepartmentView(string Name, int UserCount);

public interface IListDepartments
{
    Task<DepartmentView[]> Execute(CancellationToken ct);
}
