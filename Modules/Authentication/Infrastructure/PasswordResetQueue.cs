using Authentication.Application;
using Authentication.Application.Features.ForgotPassword;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class PasswordResetQueue(InfraDbContext infra, IOutbox outbox, TimeProvider clock) : IPasswordResetQueue
{
    public const string EventType = "PASSWORD_RESET_REQUESTED";

    public async Task<bool> Enqueue(string email, string ip, string traceId, CancellationToken token)
    {
        var emailKey = Convert.ToHexString(Secrets.HashToken(email));
        await infra.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({ip}, 71049002))", token);
        await infra.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({email}, 71049003))", token);

        var now = clock.GetUtcNow();
        var ipSince = now.AddMinutes(-1);
        var recentlyRequested = await infra.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM infra.outbox
            WHERE destination = 'MAIL' AND event_type = 'PASSWORD_RESET_REQUESTED'
                AND payload->>'emailKey' = {emailKey} AND created_at > {ipSince}
            LIMIT 1
            """).AnyAsync(token);
        if (recentlyRequested) return false;

        var recentIpCount = await infra.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM infra.outbox
            WHERE destination = 'MAIL' AND event_type = 'PASSWORD_RESET_REQUESTED'
                AND payload->>'ip' = {ip} AND created_at > {ipSince}
            LIMIT 10
            """).CountAsync(token);
        if (recentIpCount >= 10) return false;

        await outbox.AddAsync(Guid.CreateVersion7(), OutboxDestination.Mail, EventType,
            new ResetRequestMessage(email, emailKey, ip, traceId), token);
        return true;
    }
}

internal sealed record ResetRequestMessage(string Email, string EmailKey, string Ip, string TraceId);
