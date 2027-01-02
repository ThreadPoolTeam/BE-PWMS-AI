using System.Diagnostics;
using System.Globalization;
using BuildingBlocks.Exceptions;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BuildingBlocks.Web;

public sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var causes = Causes(exception).ToArray();
        var problem = exception switch
        {
            AppException e => ApiProblemExtensions.Problem(e.Status, e.Code, e.Message, e.Errors),
            ValidationException e => RequestValidationFilter.ValidationProblem(e.Errors),
            BadHttpRequestException e => ApiProblemExtensions.Problem(e.StatusCode),
            InvalidDataException when context.Request.HasFormContentType => ApiProblemExtensions.Problem(400),
            _ => DatabaseProblem(causes),
        };

        if (exception is AppException { Details: { } details })
            foreach (var entry in details) problem.Extensions[entry.Key] = entry.Value;

        if (problem.Status is >= 500)
        {
            var traceId = ApiProblemExtensions.TraceId(context);
            foreach (var cause in causes)
            {
                var postgres = cause as PostgresException;
                // The exception object and its message can disclose SQL, parameter values or connection details.
                logger.LogError("API failure {TraceId} {ExceptionType} {SqlState} {ConstraintName}{NewLine}{StackTrace}",
                    traceId, cause.GetType().FullName, postgres?.SqlState, postgres?.ConstraintName,
                    Environment.NewLine, new StackTrace(cause, fNeedFileInfo: false).ToString());
            }
        }

        var retryAfter = (exception as AppException)?.RetryAfterSeconds ?? (problem.Status == 429 ? 60 : null);
        if (retryAfter is not null && !context.Response.Headers.ContainsKey("Retry-After"))
        {
            context.Response.Headers.RetryAfter = retryAfter.Value.ToString(CultureInfo.InvariantCulture);
        }

        context.Response.StatusCode = problem.Status!.Value;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem });
    }

    private static ProblemDetails DatabaseProblem(Exception[] causes)
    {
        if (causes.Any(e => e is DbUpdateConcurrencyException))
            return ApiProblemExtensions.Problem(409, ApiCodes.VersionConflict, "Dữ liệu đã thay đổi, vui lòng tải lại");

        var states = causes.OfType<PostgresException>().Select(p => p.SqlState).ToArray();
        if (states.Contains(PostgresErrorCodes.UniqueViolation))
            return ApiProblemExtensions.Problem(409, ApiCodes.Duplicate, "Thông tin định danh đã tồn tại");
        if (states.Any(s => s is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected))
            return ApiProblemExtensions.Problem(409, ApiCodes.Conflict, "Giao dịch có xung đột, vui lòng thử lại");

        if (states.Any(IsPostgresUnavailable) || causes.Any(e => e is NpgsqlException { IsTransient: true } and not PostgresException))
            return ApiProblemExtensions.Problem(503);

        return ApiProblemExtensions.Problem(500);
    }

    private static bool IsPostgresUnavailable(string state) =>
        state.StartsWith("08", StringComparison.Ordinal) ||
        state is PostgresErrorCodes.AdminShutdown or PostgresErrorCodes.CrashShutdown or
            PostgresErrorCodes.CannotConnectNow or PostgresErrorCodes.TooManyConnections or PostgresErrorCodes.QueryCanceled;

    private static IEnumerable<Exception> Causes(Exception exception)
    {
        yield return exception;
        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions.SelectMany(Causes)) yield return inner;
        }
        else if (exception.InnerException is { } inner)
        {
            foreach (var cause in Causes(inner)) yield return cause;
        }
    }
}
