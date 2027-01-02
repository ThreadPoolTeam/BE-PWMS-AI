using Microsoft.AspNetCore.Identity;

namespace Authentication.Domain;

public sealed class User : IdentityUser<Guid>
{
    public required string EmployeeCode { get; set; }
    public required string NormalizedEmployeeCode { get; set; }
    public required string FullName { get; set; }
    public required string Department { get; set; }
    public string? AvatarKey { get; set; }
    public bool IsActive { get; set; } = true;
    public string? DeactivationReason { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset[] FailedLoginTimes { get; set; } = [];

    /// <summary>Kept after an unlock, to count how many accounts were locked recently.</summary>
    public DateTimeOffset? LastLockedAt { get; private set; }
    public DateTimeOffset? LockoutNoticeAt { get; set; }

    /// <summary>The owner has set a password, so the account can sign in and recover its password.</summary>
    public bool IsActivated => ActivatedAt is not null;

    public bool IsLocked(DateTimeOffset now) => LockoutEnd > now;

    public bool RecordFailedLogin(DateTimeOffset now, SecurityPolicy policy)
    {
        FailedLoginTimes = [.. FailedLoginTimes.Where(t => t > now.AddMinutes(-policy.FailedLoginWindowMinutes)), now];
        AccessFailedCount = FailedLoginTimes.Length;
        if (AccessFailedCount < policy.FailedLoginLimit) return false;

        ClearLockout();
        LockoutEnd = now.AddMinutes(policy.LockoutMinutes);
        LastLockedAt = now;
        return true;
    }

    public void ClearLockout()
    {
        FailedLoginTimes = [];
        AccessFailedCount = 0;
        LockoutEnd = null;
    }

    public void Touch(DateTimeOffset now)
    {
        Version++;
        UpdatedAt = now;
    }
}
