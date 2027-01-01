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
    // A late code is useless, while a late warning still matters.
    private static readonly TimeSpan NoticeLifetime = TimeSpan.FromHours(24);

    private static TimeSpan Lifetime(string eventType) =>
        eventType == SecurityNotices.EventType ? NoticeLifetime : TimeSpan.FromMinutes(15);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cleanup = ExpireRecoveryRequests(stoppingToken);
        if (!mail.IsConfigured)
        {
            logger.LogWarning("Identity mail delivery is paused because SMTP settings are missing or invalid.");
            return cleanup;
        }

        return Task.WhenAll(
            cleanup,
            Process([Invitations.EventType], stoppingToken),
            Process([PasswordResetQueue.EventType, OtpCodes.VerificationRequested, EmailChangeNotice.EventType,
                TwoStepStore.CodeRequested], stoppingToken),
            Process([SecurityNotices.EventType], stoppingToken));
    }

    private async Task ExpireRecoveryRequests(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var infra = scope.ServiceProvider.GetRequiredService<InfraDbContext>();
                var now = clock.GetUtcNow();
                var pendingCutoff = now.AddMinutes(-15);
                var noticeCutoff = now - NoticeLifetime;
                var retentionCutoff = now.AddHours(-1);
                await infra.Database.ExecuteSqlInterpolatedAsync($"""
                    WITH expired AS (
                        SELECT event_id, destination FROM infra.outbox
                        WHERE destination = 'MAIL'
                          AND event_type IN ({PasswordResetQueue.EventType}, {OtpCodes.VerificationRequested}, {EmailChangeNotice.EventType}, {TwoStepStore.CodeRequested})
                          AND created_at <= {pendingCutoff}
                          AND (state = 'PENDING' OR (state = 'LEASED' AND lease_until <= {now}))
                        ORDER BY created_at LIMIT 500 FOR UPDATE SKIP LOCKED
                    )
                    UPDATE infra.outbox work SET state = 'DEAD', lease_until = NULL, payload = work.payload - 'email'
                    FROM expired WHERE expired.event_id = work.event_id AND expired.destination = work.destination;

                    WITH old AS (
                        SELECT event_id, destination FROM infra.outbox
                        WHERE destination = 'MAIL'
                          AND event_type IN ({PasswordResetQueue.EventType}, {OtpCodes.VerificationRequested}, {EmailChangeNotice.EventType}, {TwoStepStore.CodeRequested})
                          AND created_at <= {retentionCutoff} AND state IN ('SENT', 'SKIPPED', 'DEAD')
                          AND payload ?| array['email', 'emailKey', 'ip', 'userId']
                        ORDER BY created_at LIMIT 500 FOR UPDATE SKIP LOCKED
                    )
                    UPDATE infra.outbox work SET payload = work.payload - array['email', 'emailKey', 'ip', 'userId']
                    FROM old WHERE old.event_id = work.event_id AND old.destination = work.destination;

                    UPDATE infra.outbox SET state = 'DEAD', lease_until = NULL, payload = jsonb_build_object()
                    WHERE destination = 'MAIL' AND event_type = {SecurityNotices.EventType} AND created_at <= {noticeCutoff}
                      AND (state = 'PENDING' OR (state = 'LEASED' AND lease_until <= {now}));
                    """, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Identity mail retention processing failed ({ErrorType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task Process(string[] eventTypes, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                for (var index = 0; index < 10 && await DeliverNext(eventTypes, stoppingToken); index++)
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

    private async Task<bool> DeliverNext(string[] eventTypes, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var infra = scope.ServiceProvider.GetRequiredService<InfraDbContext>();
        var unit = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var job = await unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var item = await infra.Outbox.FromSqlInterpolated($"""
                SELECT * FROM infra.outbox WHERE destination = 'MAIL'
                    AND event_type = ANY({eventTypes})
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
        if (job.Attempts <= 5 &&
            (job.EventType == Invitations.EventType || job.CreatedAt > clock.GetUtcNow() - Lifetime(job.EventType)))
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(35));
            try
            {
                var message = await delivery.Prepare(job, deadline.Token);
                if (message is not null && await delivery.CanSend(job, message, deadline.Token))
                {
                    await mail.Send(message, deadline.Token);
                    state = OutboxState.Sent;
                }
                else state = OutboxState.Skipped;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Identity mail delivery failed ({ErrorType}), attempt {Attempt}.",
                    ex.GetType().Name, job.Attempts);
                if (job.Attempts < 5) state = OutboxState.Pending;
            }
        }

        await delivery.Finish(job, state, ct);
        return true;
    }
}
