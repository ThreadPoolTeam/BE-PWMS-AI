namespace Authentication.Application.Features.GetSecuritySettings;

internal sealed class GetSecuritySettingsHandler(ISettingsRevisions revisions) : IGetSecuritySettings
{
    public async Task<SettingView> Execute(CancellationToken ct) => SecurityRevision.View(await revisions.Current(ct));
}
