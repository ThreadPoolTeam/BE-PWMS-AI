namespace Pwms.Integration.Tests;

internal static class IdentityEndpointPolicyMatrix
{
    public const string Anonymous = "Anonymous";

    // These expectations come from the API contract, independently of MVC endpoint metadata.
    public static readonly IReadOnlyDictionary<(string Method, string Route), string> Expected = """
        GET auth/antiforgery Anonymous
        GET auth/password-policy Anonymous
        POST auth/login Anonymous
        POST auth/login/verify Anonymous
        POST auth/login/resend-code Anonymous
        POST auth/login/authenticator Anonymous
        POST auth/login/authenticator/confirm Anonymous
        GET auth/two-step SignedIn
        DELETE auth/two-step/devices/{id} SignedIn
        DELETE auth/two-step/devices SignedIn
        POST auth/two-step/recovery-codes SignedIn
        POST auth/refresh Anonymous
        POST auth/logout Anonymous
        POST auth/forgot-password Anonymous
        POST auth/forgot-password/verify-otp Anonymous
        POST auth/reset-password Anonymous
        POST auth/email-verification/send SignedIn
        POST auth/email-verification/confirm SignedIn
        GET profile SignedIn
        PUT profile SignedIn
        PUT profile/password SignedIn
        GET profile/avatar SignedIn
        PUT profile/avatar SignedIn
        DELETE profile/avatar SignedIn
        GET profile/sessions SignedIn
        DELETE profile/sessions/{id} SignedIn
        GET users USER_MANAGE
        POST users USER_MANAGE
        GET users/summary USER_MANAGE
        GET users/departments USER_MANAGE
        GET users/{id} USER_MANAGE
        PUT users/{id} USER_MANAGE
        PUT users/{id}/roles USER_MANAGE
        POST users/{id}/deactivate USER_MANAGE
        POST users/{id}/activate USER_MANAGE
        POST users/{id}/unlock USER_MANAGE
        POST users/{id}/reset-two-step USER_MANAGE
        POST users/{id}/revoke-sessions USER_MANAGE
        POST users/{id}/resend-invitation USER_MANAGE
        GET users/{id}/avatar SignedIn
        GET users/import-template USER_MANAGE
        POST users/import USER_MANAGE
        GET users/imports/{id} USER_MANAGE
        GET roles ReadRoles
        POST roles ROLE_MANAGE
        GET roles/{id} ROLE_MANAGE
        PUT roles/{id} ROLE_MANAGE
        PUT roles/{id}/permissions ROLE_MANAGE
        POST roles/{id}/deactivate ROLE_MANAGE
        POST roles/{id}/activate ROLE_MANAGE
        GET permissions ROLE_MANAGE
        GET security-settings CONFIG_MANAGE
        PUT security-settings CONFIG_MANAGE
        GET security-settings/revisions CONFIG_MANAGE
        POST security-settings/revisions/{revision}/restore CONFIG_MANAGE
        GET audit-events AUDIT_VIEW
        GET audit-events/{id} AUDIT_VIEW
        GET audit-events/summary AUDIT_VIEW
        GET audit-events/daily AUDIT_VIEW
        GET audit-events/export AUDIT_VIEW
        """.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .ToDictionary(parts => (parts[0], "/api/v1/" + parts[1]), parts => parts[2]);
}
