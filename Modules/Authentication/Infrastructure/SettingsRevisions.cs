using Authentication.Application;
using Authentication.Application.Features.ListSecurityRevisions;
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

    public async Task<(Setting[] Items, int Total)> List(RevisionFilter filter, CancellationToken ct)
    {
        var query = Records;
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = accounts.NormalizeName(filter.Search);
            query = query.Where(s => s.Reason.ToUpper().Contains(search));
        }

        if (filter.From?.ToUniversalTime() is { } from) query = query.Where(s => s.ChangedAt >= from);
        if (filter.To?.ToUniversalTime() is { } to) query = query.Where(s => s.ChangedAt <= to);
        var items = await query.OrderByDescending(s => s.Version)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToArrayAsync(ct);
        return (items, await query.CountAsync(ct));
    }

    public void Add(Setting setting) => db.Settings.Add(setting);
}
