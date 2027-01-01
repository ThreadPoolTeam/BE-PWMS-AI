using System.Text.Json;
using Authentication.Application.Features.ListSecurityRevisions;
using Authentication.Domain;
using Pwms.Persistence;

namespace Authentication.Application;

internal interface ISettingsRevisions
{
    Task<Setting> Current(CancellationToken ct);
    Task<Setting?> Find(int version, CancellationToken ct);
    Task<(Setting[] Items, int Total)> List(RevisionFilter filter, CancellationToken ct);
    void Add(Setting setting);
}

internal static class SecurityRevision
{
    public const string Key = "security";

    public static SecurityPolicy ReadPolicy(Setting setting) =>
        JsonSerializer.Deserialize<SecurityPolicy>(setting.ValueJson, JsonSerializerOptions.Web)
        ?? throw new JsonException("Security settings are empty.");

    public static SettingView View(Setting setting) =>
        new(setting.Version, ReadPolicy(setting), setting.Reason, setting.ChangedBy, setting.ChangedAt);
}

internal sealed class SettingsChanges(ISettingsRevisions revisions, IIdentityAccounts accounts, IAdminGuard guard,
    IIdentityAudit audit, ISecurityAlerts alerts, IUnitOfWork unit, TimeProvider clock)
{
    public Task<SettingView> Append(int version, string reason, OperationContext actor,
        Func<SecurityPolicy, CancellationToken, Task<SecurityPolicy>> newValue, CancellationToken ct, int? restoredVersion = null) =>
        unit.ExecuteAsync(async token =>
        {
            await guard.Enter(actor, Access.ConfigManage, token);
            var before = await revisions.Current(token);
            if (before.Version != version) throw Errors.StaleVersion();
            var current = SecurityRevision.ReadPolicy(before);
            var value = await newValue(current, token);
            var added = new Setting(Guid.CreateVersion7(), SecurityRevision.Key, before.Version + 1,
                JsonSerializer.Serialize(value, JsonSerializerOptions.Web), reason.Trim(), actor.UserId, clock.GetUtcNow());
            revisions.Add(added);
            await accounts.Save(token);
            var view = SecurityRevision.View(added);
            await audit.Write(actor, restoredVersion is null ? "SECURITY_SETTINGS_UPDATED" : "SECURITY_SETTINGS_RESTORED",
                "SECURITY_SETTINGS", added.Id, token, SecurityRevision.View(before), new { view, restoredVersion }, reason.Trim());
            await alerts.Raise(SecurityAlert.SettingsChanged,
                $"{SecurityPolicyText.Changes(current, value)}\nLý do: {reason.Trim()}\n" +
                $"Người thực hiện: {actor.Name}, địa chỉ IP {actor.Ip ?? "không rõ"}.", value, token);
            return view;
        }, ct);
}
