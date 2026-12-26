using Audit.Domain;
using Microsoft.EntityFrameworkCore;

namespace Audit.Infrastructure.Configurations;

internal sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public DbSet<AuditEvent> Events => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("audit");
        var events = builder.Entity<AuditEvent>().ToTable("audit_events");
        events.Property(e => e.BeforeJson).HasColumnType("jsonb");
        events.Property(e => e.AfterJson).HasColumnType("jsonb");
    }
}
