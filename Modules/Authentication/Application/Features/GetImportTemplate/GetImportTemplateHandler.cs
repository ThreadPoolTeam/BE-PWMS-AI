using Authentication.Application.Features.ImportUsers;

namespace Authentication.Application.Features.GetImportTemplate;

internal sealed class GetImportTemplateHandler(IIdentityAccounts accounts, IUserImportData data, IImportWorkbook workbook)
    : IGetImportTemplate
{
    public async Task<byte[]> Execute(OperationContext actor, CancellationToken ct)
    {
        var grants = (await accounts.UserPermissions(actor.UserId!.Value, ct)).ToHashSet(StringComparer.Ordinal);
        var roles = await data.ReadActiveRoles(ct);
        return workbook.Template(roles.Where(r => grants.IsSupersetOf(r.Permissions)).Select(r => (r.Code, r.Name)));
    }
}
