namespace Authentication.Application.Features.RestoreSecurityRevision;

public interface IRestoreSecurityRevision
{
    Task<SettingView> Execute(int revision, ReasonedChange request, OperationContext actor, CancellationToken ct);
}
