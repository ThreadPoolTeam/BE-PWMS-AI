using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class SettingsRevisions(IdentityDbContext db, IdentityQueries accounts) : ISettingsRevisions
{
    private IQueryable<Setting> Records => db.Settings.AsNoTracking().Where(s => s.Key == SecurityRevision.Key);

    public Task<Setting> Current(CancellationToken ct) => accounts.CurrentSetting(ct);

    public Task<Setting?> Find(int version, CancellationToken ct) =>
        Records.SingleOrDefaultAsync(s => s.Version == version, ct);

    public async Task<(Setting[] Items, int Total)> List(int page, int pageSize, CancellationToken ct)
    {
        var items = await Records.OrderByDescending(s => s.Version).Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        return (items, await Records.CountAsync(ct));
    }

    public void Add(Setting setting) => db.Settings.Add(setting);
}
