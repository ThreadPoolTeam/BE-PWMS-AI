using System.Runtime.CompilerServices;
using System.Text.Json;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Pwms.Integration.Tests;

public sealed class ApiExceptionHandlerTests
{
    [Fact]
    public async Task Server_failure_logs_share_the_response_trace_and_capture_sanitized_nested_diagnostics()
    {
        const string secret = "private@example.test / hidden-password";
        var constraint = new PostgresException(secret, "ERROR", "ERROR", PostgresErrorCodes.ForeignKeyViolation,
            detail: secret, constraintName: "fk_user_roles_user_id");
        var nested = Raise(new InvalidOperationException(secret, Raise(constraint)));
        var result = await Handle(nested);
        Assert.Equal(500, result.Status);
        Assert.Equal("INTERNAL_ERROR", result.Body.GetProperty("code").GetString());
        Assert.DoesNotContain(secret, result.Body.GetRawText());

        var traceId = result.Body.GetProperty("traceId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(traceId));
        Assert.Equal(2, result.Records.Count);
        foreach (var record in result.Records)
        {
            Assert.Equal(traceId, record.Fields["TraceId"]);
            Assert.Contains(nameof(Raise), Assert.IsType<string>(record.Fields["StackTrace"]));
            Assert.Null(record.Exception);
            Assert.DoesNotContain(secret, record.Formatted);
        }

        var postgres = Assert.Single(result.Records, entry => (string?)entry.Fields["SqlState"] == "23503");
        Assert.Equal("fk_user_roles_user_id", postgres.Fields["ConstraintName"]);
        Assert.DoesNotContain("fk_user_roles_user_id", result.Body.GetRawText());
    }

    [Theory]
    [InlineData(406, "NOT_ACCEPTABLE")]
    [InlineData(408, "REQUEST_TIMEOUT")]
    [InlineData(410, "BAD_REQUEST")]
    [InlineData(502, "BAD_GATEWAY")]
    [InlineData(503, "SERVICE_UNAVAILABLE")]
    [InlineData(504, "GATEWAY_TIMEOUT")]
    public async Task Status_specific_problems_have_the_expected_code(int status, string code)
    {
        var result = await Handle(new BadHttpRequestException("internal exception message", status));
        Assert.Equal(status, result.Status);
        Assert.Equal(code, result.Body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(result.Body.GetProperty("title").GetString()));
        Assert.DoesNotContain("internal exception message", result.Body.GetRawText());
    }

    [Theory]
    [InlineData("08006")]
    [InlineData("57P03")]
    [InlineData("57014")]
    public async Task Postgres_connection_and_timeout_states_return_503(string sqlState)
    {
        var result = await Handle(new DbUpdateException("outer", new PostgresException("inner", "ERROR", "ERROR", sqlState)));
        Assert.Equal(503, result.Status);
        Assert.Equal("SERVICE_UNAVAILABLE", result.Body.GetProperty("code").GetString());
        Assert.Contains(result.Records, record => (string?)record.Fields["SqlState"] == sqlState);
    }

    [Fact]
    public async Task Real_postgres_connection_refusal_returns_503()
    {
        await using var connection = new NpgsqlConnection("Host=127.0.0.1;Port=1;Database=test;Username=test;Timeout=1");
        var failure = await Assert.ThrowsAnyAsync<NpgsqlException>(async () => await connection.OpenAsync());
        var result = await Handle(failure);
        Assert.Equal(503, result.Status);
        Assert.Equal("SERVICE_UNAVAILABLE", result.Body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Npgsql_timeout_inside_an_outer_exception_returns_503()
    {
        var result = await Handle(new InvalidOperationException("outer", new NpgsqlException("socket",
            new TimeoutException("private connection string"))));
        Assert.Equal(503, result.Status);
        Assert.Equal("SERVICE_UNAVAILABLE", result.Body.GetProperty("code").GetString());
        Assert.DoesNotContain(result.Records, record => record.Formatted.Contains("private connection string", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("40001", "CONFLICT")]
    [InlineData("40P01", "CONFLICT")]
    [InlineData("23505", "DUPLICATE_VALUE")]
    public async Task Postgres_conflicts_inside_aggregate_exceptions_return_409(string sqlState, string code)
    {
        var provider = new PostgresException("PostgreSQL text", "ERROR", "ERROR", sqlState);
        var result = await Handle(new AggregateException(new InvalidOperationException("Other failure"), provider));
        Assert.Equal(409, result.Status);
        Assert.Equal(code, result.Body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Entity_framework_concurrency_conflicts_return_409()
    {
        var result = await Handle(new InvalidOperationException("outer", new DbUpdateConcurrencyException("inner")));
        Assert.Equal(409, result.Status);
        Assert.Equal("VERSION_CONFLICT", result.Body.GetProperty("code").GetString());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Exception Raise(Exception failure)
    {
        try { throw failure; }
        catch (Exception caught) { return caught; }
    }

    private static async Task<(int Status, JsonElement Body, IReadOnlyList<LogRecord> Records)> Handle(Exception failure)
    {
        var logger = new CapturedLogger();
        await using var provider = new ServiceCollection().AddLogging()
            .AddSingleton<ILogger<ApiExceptionHandler>>(logger).AddApiProblems().BuildServiceProvider();
        await using var response = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = provider, TraceIdentifier = "exception-test-trace" };
        context.Response.Body = response;
        var handler = provider.GetRequiredService<IExceptionHandler>();
        Assert.True(await handler.TryHandleAsync(context, failure, CancellationToken.None));
        return (context.Response.StatusCode, JsonSerializer.Deserialize<JsonElement>(response.ToArray()), logger.Records);
    }

    private sealed record LogRecord(IReadOnlyDictionary<string, object?> Fields, Exception? Exception, string Formatted);

    private sealed class CapturedLogger : ILogger<ApiExceptionHandler>
    {
        public List<LogRecord> Records { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(state)
                .ToDictionary(entry => entry.Key, entry => entry.Value);
            Records.Add(new LogRecord(fields, exception, formatter(state, exception)));
        }
    }
}
