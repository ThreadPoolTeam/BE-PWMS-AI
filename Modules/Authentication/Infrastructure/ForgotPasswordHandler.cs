using Authentication.Application;
using Authentication.Application.Features.ForgotPassword;

using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class ForgotPasswordHandler(IdentityQueries queries,
    InfraDbContext infra, IOutbox outbox, IUnitOfWork unit, TimeProvider clock) : IForgotPassword
{
    public const string EventType = "PASSWORD_RESET_REQUESTED";

    public async Task Execute(ForgotPasswordRequest request, OperationContext actor, CancellationToken ct)
    {
        var candidate = new ForgotPasswordRequest(request.Email?.Trim());
        if (string.IsNullOrWhiteSpace(candidate.Email) || candidate.Email.Any(char.IsControl))
            return;

        var email = queries.NormalizeEmail(candidate.Email);
        var emailKey = Convert.ToHexString(Secrets.HashToken(email));
        var ip = actor.Ip ?? "unknown";
        await unit.ExecuteAsync(async token =>
        {
            await infra.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({ip}, 71049002))", token);
            await infra.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({email}, 71049003))", token);

            var now = clock.GetUtcNow();
            var ipSince = now.AddMinutes(-1);
            var emailSince = now.AddHours(-1);
            var counts = await infra.Database.SqlQuery<int>($"""
                SELECT 1 AS "Value" FROM infra.outbox
                WHERE destination = 'MAIL' AND event_type = {EventType} AND created_at > {emailSince}
                HAVING count(*) FILTER (WHERE payload->>'emailKey' = {emailKey}) >= 5
                    OR count(*) FILTER (WHERE created_at > {ipSince} AND payload->>'ip' = {ip}) >= 10
                """).AnyAsync(token);
            if (counts) return false;

            await outbox.AddAsync(Guid.CreateVersion7(), OutboxDestination.Mail, EventType,
                new ResetRequestMessage(email, emailKey, ip, actor.TraceId), token);
            return true;
        }, ct);
    }
}

internal sealed record ResetRequestMessage(string Email, string EmailKey, string Ip, string TraceId);
