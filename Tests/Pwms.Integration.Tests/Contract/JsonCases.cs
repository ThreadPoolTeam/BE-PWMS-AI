using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pwms.Integration.Tests.Contract;

internal sealed record JsonCase(string Field, string Label, JsonNode? Value, int Status, string Code, bool Omit = false);

internal static class JsonCases
{
    private const string Validation = "VALIDATION_FAILED";
    private const string Binding = "BAD_REQUEST";
    private const string Policy = "PASSWORD_POLICY";
    private const string Otp = "OTP_INVALID_OR_EXPIRED";

    public static IEnumerable<JsonCase> For(ContractRoute route) => (route.Method, route.Path) switch
    {
        (_, "/auth/login") => [.. Text("userName", 64, null),
            .. Text("password", 128, null).Select(item => item.Label == "whitespace"
                ? item with { Status = 401, Code = "INVALID_CREDENTIALS" } : item)],
        (_, "/auth/forgot-password") => Email("email", silent: true),
        (_, "/auth/forgot-password/verify-otp") => [.. Email("email", code: Otp), .. OtpField()],
        (_, "/auth/email-verification/confirm") => OtpField(),
        (_, "/auth/reset-password") =>
        [
            .. Text("resetToken", 64, new string('z', 64), bindingRequired: true),
            Value("resetToken", "one short", new string('a', 63)),
            .. PasswordFields()
        ],
        (_, "/profile") => [.. Number("version", 1), .. Phone()],
        (_, "/profile/password") => [.. Text("currentPassword", 128, null, bindingRequired: true)
            .Select(item => item.Label == "whitespace" ? item with { Code = "INVALID_CURRENT_PASSWORD" } : item),
            .. PasswordFields("contractadmin")],
        ("POST", "/users") =>
        [
            .. Text("userName", 64, "invalid/name", bindingRequired: true), .. UserFields(), .. Ids("roleIds"),
            new("isActive", "null", null, 400, Binding),
            Value("isActive", "wrong type", "invalid", 400, Binding)
        ],
        ("PUT", "/users/{id}") => [.. Number("version", 1), .. UserFields()],
        (_, "/users/{id}/roles") => [.. Number("version", 1), .. Ids("roleIds")],
        ("POST", "/roles") => [.. Identifier("sourceRoleId"), .. Text("code", 64, "invalid/code", bindingRequired: true), .. RoleFields()],
        ("PUT", "/roles/{id}") => [.. Number("version", 1), .. RoleFields()],
        (_, "/roles/{id}/permissions") => [.. Number("version", 1), .. Ids("permissionIds", allowEmpty: true)],
        ("PUT", "/security-settings") => [.. Reasoned(), .. Settings()],
        _ => Reasoned()
    };

    private static IEnumerable<JsonCase> Reasoned() =>
        [.. Number("version", 1), .. Text("reason", 500, "Control\tcharacter", bindingRequired: true)];
    private static IEnumerable<JsonCase> UserFields() =>
        [.. Email("email", bindingRequired: true), .. Text("employeeCode", 32, "invalid/code", bindingRequired: true),
            .. Text("fullName", 150, "Control\tcharacter", bindingRequired: true),
            .. Text("department", 100, "Control\tcharacter", bindingRequired: true), .. Phone()];
    private static IEnumerable<JsonCase> RoleFields() =>
        [.. Text("name", 100, "Control\tcharacter", bindingRequired: true),
            .. Text("description", 500, "Control\tcharacter", optional: true)];
    private static IEnumerable<JsonCase> Phone() =>
        [.. Text("phoneNumber", 32, "invalid-phone", optional: true, repeated: '3'),
            Value("phoneNumber", "too short", "090000000"), Value("phoneNumber", "misplaced plus", "0900+000001")];

    private static IEnumerable<JsonCase> Email(string key, bool silent = false, string code = Validation, bool bindingRequired = false) =>
        Text(key, 254, "invalid-email", code: code, bindingRequired: bindingRequired)
            .Append(Value(key, "incomplete domain", "staff@example", code: code)).Select(item =>
            silent && item.Status == 422 ? item with { Status = 204, Code = "" } : item);

    private static IEnumerable<JsonCase> OtpField() =>
        [.. Text("otp", 6, "AB1234", code: Otp), Value("otp", "five digits", "81234", code: Otp),
            Value("otp", "unicode digits", "１２３４５６", code: Otp)];

    private static IEnumerable<JsonCase> PasswordFields(string user = "contractstaff")
    {
        foreach (var item in Text("newPassword", 128, "NoDigitsHere", code: Policy))
            yield return item.Label == "over length" ? item with { Code = Validation } : item;

        yield return Value("newPassword", "no letters", "9182736451", code: Policy);
        yield return Value("newPassword", "under minimum", "87654321D", code: Policy);
        yield return Value("newPassword", "includes user name", user + "321", code: Policy);

        foreach (var item in Text("confirmPassword", 128, "MismatchValue290"))
            yield return item;
    }

    private static IEnumerable<JsonCase> Settings() =>
    [
        new("value", "missing", null, 400, Binding, Omit: true),
        new("value", "null", null, 400, Binding),
        Value("value", "wrong type", "wrong", 400, Binding),
        .. Number("value.passwordMinLength", 10, 128),
        .. Number("value.passwordHistoryCount", 3, 12),
        .. Number("value.failedLoginLimit", 1, 5),
        .. Number("value.failedLoginWindowMinutes", 15, 60),
        .. Number("value.lockoutMinutes", 15, 60),
        .. Number("value.sessionIdleMinutes", 1, 30),
        .. Number("value.sessionMaxHours", 1, 12)
    ];

    private static IEnumerable<JsonCase> Text(string field, int max, string? malformed,
        bool optional = false, char repeated = 'x', string code = Validation, bool bindingRequired = false)
    {
        var status = optional ? 200 : 422;
        yield return new(field, "missing", null, bindingRequired ? 400 : status, bindingRequired ? Binding : code, Omit: true);
        yield return new(field, "null", null, bindingRequired ? 400 : status, bindingRequired ? Binding : code);
        yield return Value(field, "empty", "", status, code);
        yield return Value(field, "whitespace", "   ", status, code);
        yield return Value(field, "wrong JSON type", 37, 400, Binding);
        if (malformed is not null) yield return Value(field, "bad format", malformed, code: code);
        var over = field switch
        {
            "email" => new string('a', 64) + "@" + new string('b', 63) + "." + new string('c', 63) + "." + new string('d', 62),
            "otp" => "8273641",
            _ => new string(repeated, max + 1)
        };
        yield return Value(field, "over length", over, code: code);
    }

    private static IEnumerable<JsonCase> Number(string field, int min, int? max = null)
    {
        yield return new(field, "missing", null, 422, Validation, Omit: true);
        yield return new(field, "null", null, 400, Binding);
        yield return Value(field, "wrong JSON type", "number?", 400, Binding);
        yield return Value(field, "below minimum", min - 1);
        if (max is { } maximum) yield return Value(field, "above maximum", maximum + 1);
    }

    private static IEnumerable<JsonCase> Identifier(string field) =>
    [
        new(field, "missing", null, 422, Validation, Omit: true),
        new(field, "null", null, 400, Binding),
        Value(field, "empty", "", 400, Binding),
        Value(field, "invalid GUID", "invalid-id", 400, Binding),
        Value(field, "empty GUID", Guid.Empty)
    ];

    private static IEnumerable<JsonCase> Ids(string field, bool allowEmpty = false) =>
    [
        new(field, "missing", null, 400, Binding, Omit: true),
        new(field, "null", null, 400, Binding),
        Value(field, "empty", Array.Empty<Guid>(), allowEmpty ? 200 : 422),
        Value(field, "wrong type", "not-an-array", 400, Binding),
        Value(field, "null entry", new string?[] { null }, 400, Binding),
        Value(field, "invalid GUID", new[] { "invalid-id" }, 400, Binding),
        Value(field, "empty GUID", new[] { Guid.Empty }),
        Value(field, "duplicate", new[] { DuplicateId, DuplicateId })
    ];

    private static readonly Guid DuplicateId = Guid.Parse("19685629-b004-4bb1-a14a-69a3154d0880");

    private static JsonCase Value(string field, string label, object value, int status = 422, string code = Validation) =>
        new(field, label, JsonSerializer.SerializeToNode(value), status, code);
}
