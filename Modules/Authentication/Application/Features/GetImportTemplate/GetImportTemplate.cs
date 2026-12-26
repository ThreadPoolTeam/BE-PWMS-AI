namespace Authentication.Application.Features.GetImportTemplate;

public interface IGetImportTemplate
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    Task<byte[]> Execute(OperationContext actor, CancellationToken ct);
}
