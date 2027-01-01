using Authentication.Domain;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure.Configurations;

internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordHistory> PasswordHistory => Set<PasswordHistory>();
    public DbSet<PasswordResetToken> ResetTokens => Set<PasswordResetToken>();
    public DbSet<EmailOtp> Otps => Set<EmailOtp>();
    public DbSet<AccountInvitation> Invitations => Set<AccountInvitation>();
    public DbSet<UserImport> Imports => Set<UserImport>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<LoginFailure> LoginFailures => Set<LoginFailure>();
    public DbSet<LoginChallenge> LoginChallenges => Set<LoginChallenge>();
    public DbSet<AuthenticatorApp> AuthenticatorApps => Set<AuthenticatorApp>();
    public DbSet<RecoveryCode> RecoveryCodes => Set<RecoveryCode>();
    public DbSet<TrustedDevice> TrustedDevices => Set<TrustedDevice>();
    public DbSet<SecurityAlert> SecurityAlerts => Set<SecurityAlert>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("iam");
        var users = builder.Entity<User>().ToTable("users");
        users.Ignore(u => u.UserName).Ignore(u => u.NormalizedUserName);
        users.Ignore(u => u.SecurityStamp).Ignore(u => u.ConcurrencyStamp)
            .Ignore(u => u.PhoneNumberConfirmed).Ignore(u => u.TwoFactorEnabled).Ignore(u => u.LockoutEnabled);
        users.Property(u => u.Version).IsConcurrencyToken();

        var roles = builder.Entity<Role>().ToTable("roles");
        roles.Ignore(r => r.ConcurrencyStamp);
        roles.Property(r => r.Version).IsConcurrencyToken();

        var userRoles = builder.Entity<UserRole>().ToTable("user_roles");
        userRoles.HasKey(r => new { r.UserId, r.RoleId });
        userRoles.HasOne<User>().WithMany().HasForeignKey(r => r.UserId);
        userRoles.HasOne<Role>().WithMany().HasForeignKey(r => r.RoleId);

        builder.Entity<Permission>().ToTable("permissions");
        var rolePermissions = builder.Entity<RolePermission>().ToTable("role_permissions");
        rolePermissions.HasKey(r => new { r.RoleId, r.PermissionId });
        rolePermissions.HasOne<Role>().WithMany().HasForeignKey(r => r.RoleId);
        rolePermissions.HasOne<Permission>().WithMany().HasForeignKey(r => r.PermissionId);

        builder.Entity<UserSession>().ToTable("user_sessions").HasOne<User>().WithMany().HasForeignKey(s => s.UserId);
        var refreshTokens = builder.Entity<RefreshToken>().ToTable("refresh_tokens");
        refreshTokens.HasOne<UserSession>().WithMany().HasForeignKey(t => t.SessionId);
        refreshTokens.HasOne<RefreshToken>().WithMany().HasForeignKey(t => t.ReplacedById);
        builder.Entity<PasswordHistory>().ToTable("password_history");
        builder.Entity<PasswordResetToken>().ToTable("password_reset_tokens");
        builder.Entity<EmailOtp>().ToTable("email_otps");
        builder.Entity<AccountInvitation>().ToTable("account_invitations").HasKey(i => i.UserId);
        builder.Entity<UserImport>().ToTable("user_imports");
        builder.Entity<Setting>().ToTable("settings").Property(s => s.ValueJson).HasColumnType("jsonb");
        builder.Entity<LoginFailure>().ToTable("login_failures").HasKey(f => new { f.Kind, f.KeyHash });
        builder.Entity<LoginChallenge>().ToTable("login_challenges");
        builder.Entity<AuthenticatorApp>().ToTable("authenticator_apps").HasKey(a => a.UserId);
        builder.Entity<RecoveryCode>().ToTable("recovery_codes");
        builder.Entity<TrustedDevice>().ToTable("trusted_devices");
        builder.Entity<SecurityAlert>().ToTable("security_alerts");
    }
}
