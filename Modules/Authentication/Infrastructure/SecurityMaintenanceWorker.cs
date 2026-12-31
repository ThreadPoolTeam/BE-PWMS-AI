using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Authentication.Infrastructure;

/// <summary>Sends grouped alerts and removes sign-in records that are no longer needed.</summary>
internal sealed class SecurityMaintenanceWorker(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<SecurityMaintenanceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await RunOnce(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Security maintenance failed ({ErrorType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task RunOnce(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var policy = await scope.ServiceProvider.GetRequiredService<IdentityQueries>().Policy(ct);
        await scope.ServiceProvider.GetRequiredService<SecurityAlerts>().SendSummaries(policy, ct);

        var now = clock.GetUtcNow();
        var yesterday = now.AddHours(-24);
        await db.LoginFailures.Where(f => f.UpdatedAt < yesterday && (f.BlockedUntil == null || f.BlockedUntil < now)).ExecuteDeleteAsync(ct);
        await db.LoginChallenges.Where(c => c.ExpiresAt < yesterday).ExecuteDeleteAsync(ct);
        await db.TrustedDevices.Where(d => d.ExpiresAt < now).ExecuteDeleteAsync(ct);
        var month = now.AddDays(-30);
        await db.SecurityAlerts.Where(a => a.SentAt < month).ExecuteDeleteAsync(ct);
    }
}
