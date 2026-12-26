using Audit.Application;
using Authentication.Application;
using Authentication.Application.Features.CreateAdmin;
using Authentication.Infrastructure;
using BuildingBlocks.Exceptions;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;

namespace Pwms.Integration.Tests.Contract;

public sealed class CoverageGuards(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Every_route_and_access_policy_matches_the_contract_table()
    {
        await using var api = await postgres.IsolatedApi();
        var endpoints = api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        var actual = endpoints.SelectMany(endpoint =>
        {
            var pattern = "/" + endpoint.RoutePattern.RawText!.TrimStart('/');
            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"];
            return methods.Select(method => new
            {
                Key = $"{method} {pattern}",
                Anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null,
                Policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                    .Select(data => data.Policy).ToArray()
            });
        }).ToArray();

        Assert.Equal(48, ContractRoutes.All.Length);
        Assert.Equal(ContractRoutes.All.Select(r => r.Key).Concat(ContractRoutes.InfrastructureRoutes).Order(),
            actual.Select(route => route.Key).Order());
        var discrepancies = new List<string>();
        foreach (var row in ContractRoutes.All)
        {
            var matched = Assert.Single(actual, route => route.Key == row.Key);
            var permission = row.Access switch
            {
                AccessLevel.SignedIn => "SignedIn",
                AccessLevel.Users => "USER_MANAGE",
                AccessLevel.Roles => "ROLE_MANAGE",
                AccessLevel.ReadRoles => "ReadRoles",
                AccessLevel.Config => "CONFIG_MANAGE",
                AccessLevel.Audit => "AUDIT_VIEW",
                _ => null
            };
            if (permission is null ? !matched.Anonymous || matched.Policies.Length != 0
                : matched.Anonymous || !matched.Policies.SequenceEqual([permission]))
                discrepancies.Add($"{row.Key} expected {permission ?? "anonymous"} but found [{string.Join(", ", matched.Policies)}]");
        }
        Assert.Empty(discrepancies);
    }

    internal static readonly (string Code, int Status, string Reason)[] ProtocolExceptions =
    [
        ("REQUEST_TIMEOUT", 408, "The service has no server-side request deadline that emits HTTP 408."),
        ("BAD_GATEWAY", 502, "The current HTTP endpoints do not proxy a downstream service."),
        ("GATEWAY_TIMEOUT", 504, "The current HTTP endpoints have no synchronous downstream gateway timeout.")
    ];

    [Fact]
    public void Every_error_code_has_an_executed_HTTP_witness_or_a_tested_exception()
    {
        var definitions = new[] { typeof(ApiCodes).Assembly, typeof(IdentityCodes).Assembly, typeof(AuditCodes).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsAbstract && type.IsSealed && type.Name.EndsWith("Codes", StringComparison.Ordinal))
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!).ToArray();

        var witnessed = ErrorCodeContract.Cases.Select(row => (string)row[0]);
        Assert.Equal(definitions.Order(), witnessed.Concat(ProtocolExceptions.Select(row => row.Code))
            .Append("ADMIN_ALREADY_EXISTS").Order());
        Assert.Equal(definitions.Length, definitions.Distinct().Count());
    }

    public static IEnumerable<object[]> UnreachableProtocolCodes =>
        ProtocolExceptions.Select(row => new object[] { row.Code, row.Status, row.Reason });

    [Theory, MemberData(nameof(UnreachableProtocolCodes))]
    public void Unreachable_protocol_codes_have_localized_problem_mapping(string code, int status, string reason)
    {
        Assert.False(string.IsNullOrWhiteSpace(reason));
        var problem = ApiProblemExtensions.Problem(status);
        Assert.Equal(status, problem.Status);
        Assert.Equal(code, problem.Extensions["code"]);
        ContractAssert.Vietnamese(problem.Title);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyDictionary<string, string[]>>(problem.Extensions["errors"]));
    }

    [Fact]
    public async Task Admin_already_exists_is_reported_by_the_cli_handler()
    {
        await using var api = await postgres.IsolatedApi();
        var request = new CreateAdminRequest("bootstrap", "bootstrap@example.test", "BOOT01", "Quản trị viên", "Kho");
        await using var serviceScope = api.Factory.Services.CreateAsyncScope();
        var handler = serviceScope.ServiceProvider.GetRequiredService<CreateAdminHandler>();
        var password = await handler.Execute(request, CancellationToken.None);
        Assert.Equal(16, password.Length);
        var error = await Assert.ThrowsAsync<AppException>(() => handler.Execute(request, CancellationToken.None));
        Assert.Equal(409, error.Status);
        Assert.Equal("ADMIN_ALREADY_EXISTS", error.Code);
        ContractAssert.Vietnamese(error.Message);
        Assert.DoesNotContain(password, error.Message);
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.users"));
    }
}
