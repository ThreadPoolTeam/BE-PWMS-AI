using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class Invitations(IdentityDbContext db, IOutbox outbox, TimeProvider clock) : IAccountInvitations
{
    public const string EventType = "ACCOUNT_INVITATION";

    public async Task Enqueue(User user, Guid? importId, OperationContext actor, CancellationToken ct, bool replacesEmail = false)
    {
        var invitation = await db.Invitations.FindAsync([user.Id], ct);
        var jobId = Guid.CreateVersion7();
        if (invitation is null)
        {
            invitation = new AccountInvitation { UserId = user.Id, ImportId = importId };
            db.Invitations.Add(invitation);
        }

        invitation.ReplacesEmail = replacesEmail;
        invitation.DeliveryId = jobId;
        invitation.Status = AccountInvitation.Pending;
        invitation.Attempts = 0;
        invitation.QueuedAt = clock.GetUtcNow();
        invitation.SentAt = null;
        invitation.ExpiresAt = null;
        ClearPassword(user, invitation.QueuedAt);
        await db.SaveChangesAsync(ct);
        await outbox.AddAsync(jobId, OutboxDestination.Mail, EventType, new UserMailRequest(user.Id, actor.TraceId), ct);
    }

    public async Task InvalidateTemporaryPassword(User user, DateTimeOffset now, CancellationToken ct)
    {
        ClearPassword(user, now);
        await CancelPending(user.Id, ct);
    }

    /// <summary>Clears the password of an undelivered invitation so that activation sends a new one.</summary>
    public async Task DiscardUndelivered(User user, DateTimeOffset now, CancellationToken ct)
    {
        if (await CancelPending(user.Id, ct) > 0 && user.MustChangePassword) ClearPassword(user, now);
    }

    private void ClearPassword(User user, DateTimeOffset now)
    {
        if (user.PasswordHash is { Length: > 0 } prior)
            db.PasswordHistory.Add(new PasswordHistory(Guid.CreateVersion7(), user.Id, prior, now));
        user.PasswordHash = string.Empty;
        user.TemporaryPasswordExpiresAt = null;
    }

    public async Task EnqueueNewBatch(IReadOnlyCollection<User> users, Guid importId, OperationContext actor, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var invitations = users.Select(user => new AccountInvitation
        {
            UserId = user.Id, ImportId = importId, DeliveryId = Guid.CreateVersion7(), QueuedAt = now
        }).ToArray();
        db.Invitations.AddRange(invitations);
        await db.SaveChangesAsync(ct);
        await outbox.AddBatchAsync(invitations.Select(item => new OutboxEvent(item.DeliveryId,
            OutboxDestination.Mail, EventType, new UserMailRequest(item.UserId, actor.TraceId))).ToArray(), ct);
    }

    public Task<bool> IsCoolingDown(Guid userId, DateTimeOffset now, CancellationToken ct) =>
        db.Invitations.AnyAsync(i => i.UserId == userId && i.QueuedAt > now.AddSeconds(-60), ct);

    public Task<int> CancelPending(Guid userId, CancellationToken ct) =>
        db.Invitations.Where(i => i.UserId == userId && i.Status == AccountInvitation.Pending)
            .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.Status, AccountInvitation.Failed), ct);
}
