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
            AppException e => Create(e.Status, e.Code, e.Message),
            ValidationException e => CreateValidation(e),
            BadHttpRequestException e => Create(e.StatusCode, "BAD_REQUEST", "Yêu cầu không hợp lệ"),
            _ => Create(StatusCodes.Status500InternalServerError, "INTERNAL_ERROR", "Hệ thống gặp lỗi, vui lòng thử lại"),
        };

        // Never send exception details to the client; the trace id links the response to this log entry.
        if (problem.Status >= 500) logger.LogError(exception, "Unhandled exception");

        context.Response.StatusCode = problem.Status!.Value;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem });
    }

    private static ProblemDetails Create(int status, string code, string title) =>
        new() { Status = status, Title = title, Extensions = { ["code"] = code } };

    private static ProblemDetails CreateValidation(ValidationException exception)
    {
        var problem = Create(StatusCodes.Status422UnprocessableEntity, "VALIDATION_FAILED", "Dữ liệu chưa hợp lệ");
        problem.Extensions["errors"] = exception.Errors
            .GroupBy(e => char.ToLowerInvariant(e.PropertyName[0]) + e.PropertyName[1..])
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
        return problem;
    }
}
