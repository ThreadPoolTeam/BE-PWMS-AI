using Microsoft.EntityFrameworkCore;

namespace Pwms.Persistence.Outbox;

public sealed class InfraDbContext(DbContextOptions<InfraDbContext> options) : DbContext(options)
{
    public const string Schema = "infra";

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.ToTable("outbox", table =>
            {
                table.HasCheckConstraint("ck_outbox_destination", "destination IN ('MONGO','INBOX','SIGNALR','EXPORT','MAIL')");
                table.HasCheckConstraint("ck_outbox_state", "state IN ('PENDING','LEASED','SENT','DEAD','SKIPPED')");
                table.HasCheckConstraint("ck_outbox_attempts", "attempts >= 0");
            });
            entity.HasKey(m => new { m.EventId, m.Destination });
            entity.Property(m => m.Destination).HasConversion(v => v.ToString().ToUpperInvariant(), v => Enum.Parse<OutboxDestination>(v, true));
            entity.Property(m => m.State).HasConversion(v => v.ToString().ToUpperInvariant(), v => Enum.Parse<OutboxState>(v, true));
            entity.Property(m => m.Payload).HasColumnType("jsonb");
            entity.HasIndex(m => new { m.State, m.NextAttemptAt });
        });
    }
}
