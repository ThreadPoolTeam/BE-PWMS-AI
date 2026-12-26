namespace Authentication.Application.Features.GetImportTemplate;

public interface IGetImportTemplate
{
    Task<byte[]> Execute(OperationContext actor, CancellationToken ct);
}
