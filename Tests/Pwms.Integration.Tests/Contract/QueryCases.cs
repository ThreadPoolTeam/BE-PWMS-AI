namespace Pwms.Integration.Tests.Contract;

internal sealed record QueryCase(string Query, int Status, string Code, params string[] Fields);

internal static class QueryCases
{
    private const string Binding = "BAD_REQUEST";
    private const string Validation = "VALIDATION_FAILED";
    private const string DateRange = "AUDIT_DATE_RANGE";

    public static IEnumerable<QueryCase> For(ContractRoute route) => (route.Method, route.Path) switch
    {
        ("GET", "/users") => [.. Paging(), Bound("roleId", "invalid"), Bound("isActive", "invalid"),
            Bound("isActivated", "invalid"), Bound("isLocked", "invalid"),
            Invalid("department", new string('x', 101)), Invalid("search", new string('x', 255)),
            .. Sort("fullName")],
        ("GET", "/users/summary") => [Bound("roleId", "invalid"),
            Invalid("department", new string('x', 101)), Invalid("search", new string('x', 255))],
        ("GET", "/roles") => [.. Paging(), Bound("isActive", "invalid"), Bound("isSystem", "invalid"),
            Bound("permissionId", "invalid"),
            Invalid("search", new string('x', 101)), .. Sort("memberCount")],
        (_, "/profile/sessions") => [.. Paging(), .. Period(), Bound("isActive", "invalid"),
            Invalid("search", new string('x', 101))],
        (_, "/security-settings/revisions") => [.. Paging(), .. Period(), Invalid("search", new string('x', 501)),
            .. Sort("version")],
        (_, "/users/import") => [Bound("dryRun", "invalid"), Bound("dryRun", "")],
        (_, "/audit-events/summary") =>
        [
            Bound("day", "2026-02-30"), new("day=0001-01-01", 422, DateRange),
            new("day=9999-12-31", 422, DateRange), new("day=2024-02-29", 200, "")
        ],
        ("GET", "/audit-events") => [.. Paging(), .. Audit(), .. Sort("occurredAt")],
        (_, "/audit-events/daily") =>
        [
            Bound("from", "2026-02-30"), Bound("to", "bad-date"), new("from=2026-02-02&to=2026-02-01", 422, DateRange),
            new("from=2024-01-01&to=2025-01-01", 422, DateRange), new("from=2024-01-01&to=2024-12-31", 200, ""),
            new("to=0001-01-01", 422, DateRange), new("to=9999-12-31", 422, DateRange)
        ],
        (_, "/audit-events/export") => Audit(),
        _ => []
    };

    private static IEnumerable<QueryCase> Paging() =>
    [
        Bound("page", "not-a-number"), Bound("pageSize", "not-a-number"), Bound("page", ""), Bound("pageSize", ""),
        Bound("page", "2147483648"), Invalid("page", "0"), Invalid("page", "-1"), Invalid("pageSize", "0"),
        Invalid("pageSize", "-1"), Invalid("pageSize", "201"), new("page=1&pageSize=1", 200, ""),
        new("page=2&pageSize=200", 200, "")
    ];

    private static IEnumerable<QueryCase> Period() =>
    [
        Bound("from", "bad-date"), Bound("to", "2026-02-30"),
        new("from=2026-02-02T00%3A00%3A00Z&to=2026-02-01T00%3A00%3A00Z", 422, Validation, "to"),
        new("from=2026-02-01T00%3A00%3A00%2B07%3A00&to=2026-02-02T00%3A00%3A00%2B07%3A00", 200, "")
    ];

    private static IEnumerable<QueryCase> Audit() =>
    [
        Bound("from", "bad-date"), Bound("to", "2026-02-30"), Bound("actorId", "invalid"),
        Bound("targetId", "invalid"), Bound("succeeded", "invalid"),
        Invalid("action", "bad!"), Invalid("action", new string('x', 101)),
        Invalid("targetType", "bad!"), Invalid("targetType", new string('x', 101)),
        new("from=2026-12-01&to=2026-11-01", 422, DateRange),
        new("from=2024-01-01&to=2025-01-02", 422, DateRange),
        new("from=2024-01-01&to=2025-01-01", 200, ""),
        new("to=0001-01-01T00%3A00%3A00Z", 422, DateRange),
        new("from=9999-12-31T00%3A00%3A00Z", 422, DateRange)
    ];

    private static IEnumerable<QueryCase> Sort(string field) =>
    [
        Invalid("sort", "passwordHash"), Invalid("sort", "-"), Invalid("sort", "--" + field),
        new("sort=" + field, 200, ""), new("sort=-" + field, 200, "")
    ];

    private static QueryCase Bound(string key, string value) => new($"{key}={value}", 400, Binding, key);
    private static QueryCase Invalid(string key, string value) => new($"{key}={value}", 422, Validation, key);
}
