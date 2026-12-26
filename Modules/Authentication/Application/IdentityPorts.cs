using Authentication.Application.Features.ListSessions;
using Authentication.Domain;
using Microsoft.AspNetCore.Identity;

namespace Authentication.Application;

internal interface IIdentityAccounts
{
    Task LockAdministration(CancellationToken ct);
    Task<bool> HasAdministrator(CancellationToken ct);
    Task<User?> LookupLogin(string normalizedName, CancellationToken ct);
    Task<User?> LockUser(Guid userId, CancellationToken ct);
    Task<User?> LockUserByName(string normalizedName, CancellationToken ct);
    Task<User> RequireActor(OperationContext actor, DateTimeOffset now, CancellationToken ct);
    Task<string[]> UserPermissions(Guid userId, CancellationToken ct, bool includeInactive = false);
    Task<SecurityPolicy> Policy(CancellationToken ct);
    string NormalizeName(string value);
    string NormalizeEmail(string value);
    Task<string?> AvatarKey(Guid userId, CancellationToken ct);
    Task Save(CancellationToken ct);
    Task CheckConnection(CancellationToken ct);
}

internal interface IIdentityPasswords
{
    PasswordVerificationResult Verify(User user, string hash, string password);
    PasswordVerificationResult VerifyLogin(User? user, string password);
    void UpgradeHash(User user, string password);
    Task Change(User user, string? newPassword, string? confirmPassword, SecurityPolicy policy, DateTimeOffset now, CancellationToken ct);
    string IssueTemporary(User user, DateTimeOffset now);
    Task InvalidateResetTokens(Guid userId, DateTimeOffset now, CancellationToken ct);
}

internal sealed record RefreshOwner(Guid UserId, Guid SessionId);

internal interface IIdentitySessions
{
    Task<SessionIdentity?> Read(Guid userId, Guid sessionId, CancellationToken ct);
    UserSession Create(User user, OperationContext actor, SecurityPolicy policy, DateTimeOffset now);
    (RefreshToken Token, SessionGrant Grant) Issue(User user, UserSession session, SecurityPolicy policy, DateTimeOffset now);
    Task<int> Revoke(Guid userId, DateTimeOffset now, string reason, CancellationToken ct, Guid? keep = null);
    Task<RefreshOwner?> LocateRefreshOwner(byte[] hash, CancellationToken ct);
    Task<RefreshToken> LockRefresh(byte[] hash, CancellationToken ct);
    Task<RefreshToken> ReadRefresh(Guid sessionId, byte[] hash, CancellationToken ct);
    Task<bool> IsCurrentRefresh(Guid? tokenId, Guid sessionId, DateTimeOffset now, CancellationToken ct);
    Task<UserSession?> Find(Guid sessionId, Guid userId, CancellationToken ct);
    Task<PageResult<SessionView>> List(Guid userId, Guid? currentSessionId, int page, int pageSize, CancellationToken ct);
}

internal interface IIdentityOtp
{
    Task<int?> QueueVerification(Guid userId, OperationContext actor, CancellationToken ct);
    Task<bool> Consume(Guid? userId, string purpose, string? input, CancellationToken ct);
    Task Invalidate(Guid userId, DateTimeOffset now, CancellationToken ct, string? purpose = null);
    Task<Guid?> FindResetUser(string normalizedEmail, CancellationToken ct);
    Task<Guid?> FindResetOwner(byte[] hash, CancellationToken ct);
    Task<bool> IsResetTokenActive(byte[] hash, DateTimeOffset now, CancellationToken ct);
    void AddResetToken(Guid userId, byte[] hash, DateTimeOffset expiresAt);
}

internal interface IIdentityAudit
{
    Task Write(OperationContext actor, string action, string targetType, Guid? id, CancellationToken ct,
        object? before = null, object? after = null, string? reason = null, bool succeeded = true);
    Task WriteImportedUsers(OperationContext actor, Guid importId,
        IEnumerable<(Guid Id, string EmployeeCode, Guid[] RoleIds)> users, CancellationToken ct);
}
