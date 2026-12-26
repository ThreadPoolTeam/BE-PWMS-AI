using System.Data.Common;
using BuildingBlocks.Exceptions;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Web;

public sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            AppException e => ApiProblemExtensions.Problem(e.Status, e.Code, e.Message, e.Errors),
            ValidationException e => RequestValidationFilter.ValidationProblem(e.Errors),
            BadHttpRequestException e => ApiProblemExtensions.Problem(e.StatusCode),
            _ when IsUniqueViolation(exception) => ApiProblemExtensions.Problem(409, ApiCodes.Duplicate,
                "Thông tin định danh đã tồn tại"),
            _ => ApiProblemExtensions.Problem(500),
        };

        if (exception is AppException { Details: { } details })
            foreach (var entry in details) problem.Extensions[entry.Key] = entry.Value;

        if (problem.Status is >= 500)
            logger.LogError("Unhandled API failure ({ExceptionType})", exception.GetType().Name);

        if (problem.Status == 429 && !context.Response.Headers.ContainsKey("Retry-After"))
            context.Response.Headers.RetryAfter = "60";

        context.Response.StatusCode = problem.Status!.Value;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem });
    }

    private static bool IsUniqueViolation(Exception failure) =>
        failure.GetBaseException() is DbException { SqlState: "23505" };
}
