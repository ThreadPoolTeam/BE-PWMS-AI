namespace Authentication.Application.Features.UpdateSecuritySettings;

internal sealed class UpdateSecuritySettingsHandler(SettingsChanges settings) : IUpdateSecuritySettings
{
    public Task<SettingView> Execute(UpdateSecuritySettingsRequest request, OperationContext actor, CancellationToken ct) =>
        settings.Append(request.Version, request.Reason, actor, _ => Task.FromResult(request.Value), ct);
}
