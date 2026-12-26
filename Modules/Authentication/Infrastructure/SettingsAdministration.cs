using System.Text.Json;
using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;
using BuildingBlocks.Exceptions;
using FluentValidation;
using Pwms.Persistence;
using Authentication.Application.Features.GetSecuritySettings;
using Authentication.Application.Features.UpdateSecuritySettings;
using Authentication.Application.Features.ListSecurityRevisions;
using Authentication.Application.Features.RestoreSecurityRevision;

namespace Authentication.Infrastructure;

internal sealed class SettingsAdministration(IdentityDbContext db, IUnitOfWork unit, IdentityQueries queries,
    AdminGuard guard, IdentityAudit audit, IValidator<SecurityPolicy> validator, TimeProvider clock) : IGetSecuritySettings, IUpdateSecuritySettings,
    IListSecurityRevisions, IRestoreSecurityRevision
{
    private IQueryable<Setting> Revisions => db.Settings.AsNoTracking().Where(s => s.Key == IdentityQueries.SecurityKey);

    public async Task<SettingView> Execute(CancellationToken ct) => View(await queries.CurrentSetting(ct));

    public Task<SettingView> Execute(UpdateSecuritySettingsRequest request, OperationContext actor, CancellationToken ct) =>
        AddRevision(request.Version, request.Reason, actor, _ => Task.FromResult(request.Value), ct);

    public async Task<PageResult<SettingView>> Execute(int page, int pageSize, CancellationToken ct)
    {

        var settings = await Revisions.OrderByDescending(s => s.Version).Skip((page - 1) * pageSize)
            .Take(pageSize).ToArrayAsync(ct);
        return new PageResult<SettingView>(settings.Select(View).ToArray(), await Revisions.CountAsync(ct), page, pageSize);
    }

    public Task<SettingView> Execute(int revision, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        AddRevision(request.Version, request.Reason, actor, async token =>
        {
            var previous = await Revisions.SingleOrDefaultAsync(s => s.Version == revision, token) ?? throw Errors.NotFound();
            SecurityPolicy policy;
            try { policy = IdentityQueries.ReadPolicy(previous); }
            catch (JsonException)
            {
                throw new AppException(422, ApiCodes.ValidationFailed, "Cấu hình cũ không hợp lệ");
            }
            await validator.ValidateAndThrowAsync(policy, token);
            return policy;
        }, ct, revision);

    private Task<SettingView> AddRevision(int version, string reason, OperationContext actor,
        Func<CancellationToken, Task<SecurityPolicy>> newValue, CancellationToken ct, int? restoredVersion = null) =>
        unit.ExecuteAsync(async token =>
        {
            await guard.Enter(actor, Access.ConfigManage, token);
            var before = await queries.CurrentSetting(token);
            if (before.Version != version) throw Errors.StaleVersion();
            var value = await newValue(token);
            var added = new Setting(Guid.CreateVersion7(), IdentityQueries.SecurityKey, before.Version + 1,
                JsonSerializer.Serialize(value, JsonSerializerOptions.Web), reason.Trim(), actor.UserId, clock.GetUtcNow());
            db.Settings.Add(added);
            await db.SaveChangesAsync(token);
            var view = View(added);
            await audit.Write(actor, restoredVersion is null ? "SECURITY_SETTINGS_UPDATED" : "SECURITY_SETTINGS_RESTORED",
                "SECURITY_SETTINGS", added.Id, token, View(before), new { view, restoredVersion }, reason.Trim());
            return view;
        }, ct);

    private static SettingView View(Setting setting) =>
        new(setting.Version, IdentityQueries.ReadPolicy(setting), setting.Reason, setting.ChangedBy, setting.ChangedAt);
}
