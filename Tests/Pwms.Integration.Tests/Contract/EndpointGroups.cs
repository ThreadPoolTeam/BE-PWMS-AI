using Xunit.Abstractions;

namespace Pwms.Integration.Tests.Contract;

public sealed class AuthContract(PostgresFixture postgres, ITestOutputHelper output)
    : EndpointContract(postgres, output), IClassFixture<PostgresFixture>
{
    public static IEnumerable<object[]> Routes => ContractRoutes.Rows("auth");
    [Theory, MemberData(nameof(Routes))]
    public Task Expected_errors(string method, string path) => Errors(method, path);
    [Theory, MemberData(nameof(Routes))]
    public Task Successful_response(string method, string path) => Success(method, path);
}

public sealed class ProfileContract(PostgresFixture postgres, ITestOutputHelper output)
    : EndpointContract(postgres, output), IClassFixture<PostgresFixture>
{
    public static IEnumerable<object[]> Routes => ContractRoutes.Rows("profile");
    [Theory, MemberData(nameof(Routes))]
    public Task Expected_errors(string method, string path) => Errors(method, path);
    [Theory, MemberData(nameof(Routes))]
    public Task Successful_response(string method, string path) => Success(method, path);
}

public sealed class UserContract(PostgresFixture postgres, ITestOutputHelper output)
    : EndpointContract(postgres, output), IClassFixture<PostgresFixture>
{
    public static IEnumerable<object[]> Routes => ContractRoutes.Rows("users");
    [Theory, MemberData(nameof(Routes))]
    public Task Expected_errors(string method, string path) => Errors(method, path);
    [Theory, MemberData(nameof(Routes))]
    public Task Successful_response(string method, string path) => Success(method, path);
}

public sealed class RoleContract(PostgresFixture postgres, ITestOutputHelper output)
    : EndpointContract(postgres, output), IClassFixture<PostgresFixture>
{
    public static IEnumerable<object[]> Routes => ContractRoutes.Rows("roles");
    [Theory, MemberData(nameof(Routes))]
    public Task Expected_errors(string method, string path) => Errors(method, path);
    [Theory, MemberData(nameof(Routes))]
    public Task Successful_response(string method, string path) => Success(method, path);
}

public sealed class OversightContract(PostgresFixture postgres, ITestOutputHelper output)
    : EndpointContract(postgres, output), IClassFixture<PostgresFixture>
{
    public static IEnumerable<object[]> Routes => ContractRoutes.Rows("oversight");
    [Theory, MemberData(nameof(Routes))]
    public Task Expected_errors(string method, string path) => Errors(method, path);
    [Theory, MemberData(nameof(Routes))]
    public Task Successful_response(string method, string path) => Success(method, path);
}
