using System.Net;
using Pwms.Integration.Tests.Contract;

namespace Pwms.Integration.Tests;

public sealed class IdentityPhoneTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Taken = "+84905123456";

    [Fact]
    public async Task A_number_belongs_to_one_account_however_it_is_written()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin-a", "SYSTEM_ADMIN");
        await SetPhone(api, await api.SeedUser("owner", "WAREHOUSE_STAFF", active: false));
        var other = await api.SeedUser("other", "WAREHOUSE_STAFF");
        var role = await api.RoleId("WAREHOUSE_STAFF");
        using var admin = api.Browser();
        using var staff = api.Browser();
        await admin.Login("admin-a");
        await staff.Login("other");

        await Refused(await staff.Write(HttpMethod.Put, "/profile", new { version = 1, phoneNumber = "0905 123 456" }));
        await Refused(await admin.Write(HttpMethod.Put, $"/users/{other}", Account("other", 1, "0905123456")));
        await Refused(await admin.Write(HttpMethod.Post, "/users", new
        {
            email = "new@example.test", employeeCode = "NEW", fullName = "Người mới", department = "Kho",
            phoneNumber = Taken, roleIds = new[] { role }, isActive = false
        }));
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.users WHERE phone_number IS NOT NULL"));
    }

    [Fact]
    public async Task Accounts_that_already_share_a_number_can_change_everything_else()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin-a", "SYSTEM_ADMIN");
        var first = await api.SeedUser("first", "WAREHOUSE_STAFF");
        await SetPhone(api, first);
        await SetPhone(api, await api.SeedUser("second", "WAREHOUSE_STAFF"));
        using var admin = api.Browser();
        await admin.Login("admin-a");

        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Put, $"/users/{first}", Account("first", 1, Taken))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Put, $"/users/{first}", Account("first", 2, null))).StatusCode);
        await Refused(await admin.Write(HttpMethod.Put, $"/users/{first}", Account("first", 3, Taken)));
    }

    [Fact]
    public async Task Only_one_of_two_people_saving_the_same_number_together_gets_it()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("first", "WAREHOUSE_STAFF");
        await api.SeedUser("second", "WAREHOUSE_STAFF");
        using var first = api.Browser();
        using var second = api.Browser();
        await first.Login("first");
        await second.Login("second");

        var results = await Task.WhenAll(new[] { first, second }.Select(browser =>
            browser.Write(HttpMethod.Put, "/profile", new { version = 1, phoneNumber = Taken })));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Import_reports_every_row_with_a_number_in_use()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin-a", "SYSTEM_ADMIN");
        var owner = await api.SeedUser("owner", "WAREHOUSE_STAFF");
        // The number of the first row in the test workbook.
        await api.Sql("UPDATE iam.users SET phone_number='+84900010000' WHERE id=@id", ("id", owner));
        using var admin = api.Browser();
        await admin.Login("admin-a");

        using var response = await admin.Request(HttpMethod.Post, "/users/import", ContractEnvironment.Workbook(2), await admin.Csrf());

        await ContractAssert.Problem(response, 422, "IMPORT_ROWS_INVALID", ["rows[2].phoneNumber"]);
    }

    private static object Account(string name, int version, string? phone) => new
    {
        version, employeeCode = name, email = name + "@example.test", fullName = "Người dùng", department = "Kho", phoneNumber = phone
    };

    private static Task<object?> SetPhone(IdentityFixture api, Guid id) =>
        api.Sql("UPDATE iam.users SET phone_number=@phone WHERE id=@id", ("phone", Taken), ("id", id));

    private static Task Refused(HttpResponseMessage response) =>
        ContractAssert.Problem(response, 409, "DUPLICATE_VALUE", ["phoneNumber"]);
}
