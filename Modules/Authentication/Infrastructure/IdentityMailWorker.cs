using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pwms.Persistence;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class IdentityMailWorker(IServiceScopeFactory scopes, IIdentityMailSender mail,
    TimeProvider clock, ILogger<IdentityMailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!mail.IsConfigured)
        {
            logger.LogWarning("Identity mail delivery is paused because SMTP settings are missing or invalid.");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                for (var index = 0; index < 10 && await DeliverNext(stoppingToken); index++)
                {
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Identity mail outbox processing failed ({ErrorType}).", ex.GetType().Name);
            }
            if (!await timer.WaitForNextTickAsync(stoppingToken)) return;
        }
    }

    private async Task<bool> DeliverNext(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var infra = scope.ServiceProvider.GetRequiredService<InfraDbContext>();
        var unit = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var job = await unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var item = await infra.Outbox.FromSqlInterpolated($"""
                SELECT * FROM infra.outbox WHERE destination = 'MAIL'
                    AND event_type IN ({ForgotPasswordHandler.EventType}, {OtpCodes.VerificationRequested}, {Invitations.EventType})
                    AND ((state = 'PENDING' AND next_attempt_at <= {now})
                         OR (state = 'LEASED' AND lease_until <= {now}))
                ORDER BY next_attempt_at, event_id LIMIT 1 FOR UPDATE SKIP LOCKED
                """).SingleOrDefaultAsync(token);
            if (item is null) return null;
            item.State = OutboxState.Leased;
            item.Attempts++;
            item.LeaseUntil = now.AddMinutes(2);
            await infra.SaveChangesAsync(token);
            return item;
        }, ct);
        if (job is null) return false;

        var delivery = scope.ServiceProvider.GetRequiredService<IdentityMailDelivery>();
        var state = OutboxState.Dead;
        var sent = false;
        if (job.Attempts <= 5 &&
            (job.EventType == Invitations.EventType || job.CreatedAt > clock.GetUtcNow().AddMinutes(-15)))
        {
            try
            {
                var message = await delivery.Prepare(job, ct);
                if (message is not null)
                {
                    await mail.Send(message, ct);
                    sent = true;
                }

                state = OutboxState.Sent;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Identity mail delivery failed ({ErrorType}), attempt {Attempt}.",
                    ex.GetType().Name, job.Attempts);
                if (job.Attempts < 5) state = OutboxState.Pending;
            }
        }

        await delivery.Finish(job, state, sent, ct);
        return true;
    }
}
