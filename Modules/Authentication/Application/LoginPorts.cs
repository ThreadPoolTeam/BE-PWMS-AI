using Authentication.Application.Features.GetTwoStep;
using Authentication.Domain;

namespace Authentication.Application;

/// <summary>Cookies of the browser that signs in: the login waiting for its second step, and remembered devices.</summary>
public sealed record BrowserTokens(string? Challenge, string[] Devices);

public sealed record PendingLogin(string Token, string Method, DateTimeOffset ExpiresAt);

internal interface IHumanCheck
{
    /// <summary>Refuses a request that Cloudflare Turnstile does not accept. Calls Cloudflare, so never run it in a transaction.</summary>
    Task Verify(string? token, string? ip, SecurityPolicy policy, CancellationToken ct);

    /// <summary>Turnstile is skipped for now, so the lower failure limit applies.</summary>
    bool IsSkipped(SecurityPolicy policy);
}

internal interface ILoginFailures
{
    Task<DateTimeOffset?> BlockedUntil(string kind, string key, DateTimeOffset now, CancellationToken ct);
    Task<LoginFailure> Lock(string kind, string key, DateTimeOffset now, CancellationToken ct);
    Task<int> AccountsLockedSince(DateTimeOffset since, CancellationToken ct);
}

internal interface ITwoStepStore
{
    Task<bool> HasApp(Guid userId, CancellationToken ct);
    Task<bool> IsTrusted(Guid userId, string[] tokens, DateTimeOffset now, CancellationToken ct);
    string Trust(Guid userId, string? userAgent, DateTimeOffset now);
    Task<TrustedDeviceView[]> ListDevices(Guid userId, string[] tokens, DateTimeOffset now, CancellationToken ct);
    Task<int> ForgetDevices(Guid userId, Guid? id, CancellationToken ct);
    (string Token, LoginChallenge Challenge) Open(Guid userId, string method, DateTimeOffset now);
    Task<Guid?> FindOwner(string token, CancellationToken ct);
    Task<LoginChallenge?> Find(string? token, Guid userId, DateTimeOffset now, CancellationToken ct);

    /// <summary>Queues a new emailed code, or returns how many seconds to wait.</summary>
    Task<int?> SendCode(LoginChallenge challenge, OperationContext actor, DateTimeOffset now, CancellationToken ct);
    bool AcceptsEmailCode(LoginChallenge challenge, string? input, DateTimeOffset now);
    Task<bool> AcceptsApp(Guid userId, string? input, DateTimeOffset now, CancellationToken ct);
    string PrepareSecret(LoginChallenge challenge);

    /// <summary>Links the app once it shows the right code, and returns new recovery codes. Null when the code is wrong.</summary>
    Task<string[]?> LinkApp(LoginChallenge challenge, string? input, DateTimeOffset now, CancellationToken ct);
    Task<AuthenticatorApp?> FindApp(Guid userId, CancellationToken ct);
    Task<int> CountRecoveryCodes(Guid userId, CancellationToken ct);

    /// <summary>Replaces every recovery code, used or not, and returns the new ones.</summary>
    Task<string[]> ReplaceRecoveryCodes(Guid userId, CancellationToken ct);
    Task<bool> RemoveApp(Guid userId, CancellationToken ct);

    /// <summary>Forgets remembered devices and logins that still wait for their second step.</summary>
    Task Forget(Guid userId, DateTimeOffset now, CancellationToken ct);
}

internal interface ISecurityAlerts
{
    /// <summary>Tells administrators by mail. Must run in the transaction of the event it reports.</summary>
    Task Raise(string type, string detail, SecurityPolicy policy, CancellationToken ct);
}

internal sealed record MailNotice(string Email, string FullName, string Subject, string Intro, string Details, string Advice);

internal interface ISecurityNotices
{
    Task Send(IReadOnlyCollection<MailNotice> notices, CancellationToken ct);
}
