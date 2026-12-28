namespace Authentication.Application.Features.GetSecuritySettings;

public interface IGetSecuritySettings
{
    Task<SettingView> Execute(CancellationToken ct);
}
