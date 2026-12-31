namespace Pwms.Integration.Tests.Contract;

internal enum AccessLevel { Public, Cookie, SignedIn, Users, Roles, ReadRoles, Config, Audit }
internal enum BodyKind { None, Json, File }

internal sealed record ContractRoute(string Method, string Path, AccessLevel Access, int Status,
    BodyKind Body = BodyKind.None, bool Unverified = false)
{
    public string Key => $"{Method} /api/v1{Path}";
    public bool Writes => Method != "GET";
    public bool NeedsAccount => Access is not (AccessLevel.Public or AccessLevel.Cookie);
    public bool NeedsPermission => Access is not (AccessLevel.Public or AccessLevel.Cookie or AccessLevel.SignedIn);
}

internal static class ContractRoutes
{
    private const BodyKind Json = BodyKind.Json;
    private const BodyKind File = BodyKind.File;
    private const AccessLevel Public = AccessLevel.Public;
    private const AccessLevel Cookie = AccessLevel.Cookie;
    private const AccessLevel SignedIn = AccessLevel.SignedIn;
    private const AccessLevel Users = AccessLevel.Users;
    private const AccessLevel Roles = AccessLevel.Roles;
    private const AccessLevel Config = AccessLevel.Config;
    private const AccessLevel Audit = AccessLevel.Audit;

    public static readonly ContractRoute[] All =
    [
        new("GET", "/auth/antiforgery", Public, 200, Unverified: true),
        new("GET", "/auth/password-policy", Public, 200, Unverified: true),
        new("POST", "/auth/login", Public, 200, Json, true),
        new("POST", "/auth/login/verify", Public, 200, Json, true),
        new("POST", "/auth/login/resend-code", Public, 204, Unverified: true),
        new("POST", "/auth/login/authenticator", Public, 200, Json, true),
        new("POST", "/auth/login/authenticator/confirm", Public, 200, Json, true),
        new("GET", "/auth/two-step", SignedIn, 200),
        new("DELETE", "/auth/two-step/devices/{id}", SignedIn, 204),
        new("DELETE", "/auth/two-step/devices", SignedIn, 204),
        new("POST", "/auth/two-step/recovery-codes", SignedIn, 200, Json),
        new("POST", "/auth/refresh", Cookie, 200, Unverified: true),
        new("POST", "/auth/logout", Cookie, 204, Unverified: true),
        new("POST", "/auth/forgot-password", Public, 204, Json, true),
        new("POST", "/auth/forgot-password/verify-otp", Public, 200, Json, true),
        new("POST", "/auth/reset-password", Public, 204, Json, true),
        new("POST", "/auth/email-verification/send", SignedIn, 204, Unverified: true),
        new("POST", "/auth/email-verification/confirm", SignedIn, 204, Json, true),
        new("GET", "/profile", SignedIn, 200, Unverified: true),
        new("PUT", "/profile", SignedIn, 200, Json),
        new("PUT", "/profile/password", SignedIn, 204, Json),
        new("GET", "/profile/avatar", SignedIn, 200, Unverified: true),
        new("PUT", "/profile/avatar", SignedIn, 204, File),
        new("DELETE", "/profile/avatar", SignedIn, 204),
        new("GET", "/profile/sessions", SignedIn, 200),
        new("DELETE", "/profile/sessions/{id}", SignedIn, 204),
        new("GET", "/users", Users, 200),
        new("POST", "/users", Users, 201, Json),
        new("GET", "/users/{id}", Users, 200),
        new("PUT", "/users/{id}", Users, 200, Json),
        new("PUT", "/users/{id}/roles", Users, 200, Json),
        new("POST", "/users/{id}/deactivate", Users, 200, Json),
        new("POST", "/users/{id}/activate", Users, 200, Json),
        new("POST", "/users/{id}/unlock", Users, 200, Json),
        new("POST", "/users/{id}/reset-two-step", Users, 200, Json),
        new("POST", "/users/{id}/revoke-sessions", Users, 204, Json),
        new("POST", "/users/{id}/resend-invitation", Users, 204, Json),
        new("GET", "/users/{id}/avatar", SignedIn, 200),
        new("GET", "/users/summary", Users, 200),
        new("GET", "/users/departments", Users, 200),
        new("GET", "/users/import-template", Users, 200),
        new("POST", "/users/import", Users, 200, File),
        new("GET", "/users/imports/{id}", Users, 200),
        new("GET", "/roles", AccessLevel.ReadRoles, 200),
        new("POST", "/roles", Roles, 201, Json),
        new("GET", "/roles/{id}", Roles, 200),
        new("PUT", "/roles/{id}", Roles, 200, Json),
        new("PUT", "/roles/{id}/permissions", Roles, 200, Json),
        new("POST", "/roles/{id}/deactivate", Roles, 200, Json),
        new("POST", "/roles/{id}/activate", Roles, 200, Json),
        new("GET", "/permissions", Roles, 200),
        new("GET", "/security-settings", Config, 200),
        new("PUT", "/security-settings", Config, 200, Json),
        new("GET", "/security-settings/revisions", Config, 200),
        new("POST", "/security-settings/revisions/{revision}/restore", Config, 200, Json),
        new("GET", "/audit-events", Audit, 200),
        new("GET", "/audit-events/{id}", Audit, 200),
        new("GET", "/audit-events/summary", Audit, 200),
        new("GET", "/audit-events/daily", Audit, 200),
        new("GET", "/audit-events/export", Audit, 200)
    ];

    public static readonly string[] InfrastructureRoutes = ["* /health/live", "* /health/ready"];
    public static IEnumerable<object[]> Rows(string group) => All.Where(r => Group(r.Path) == group)
        .Select(r => new object[] { r.Method, r.Path });

    public static ContractRoute Find(string method, string path) =>
        Assert.Single(All, r => r.Method == method && r.Path == path);

    private static string Group(string path) => path.Split('/')[1] switch
    {
        "permissions" => "roles",
        "audit-events" or "security-settings" => "oversight",
        var value => value
    };
}
