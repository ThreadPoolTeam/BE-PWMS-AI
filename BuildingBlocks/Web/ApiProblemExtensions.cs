using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Web;

public static class ApiProblemExtensions
{
    public static IServiceCollection AddApiProblems(this IServiceCollection services)
    {
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddTransient<IProblemDetailsWriter, ApiProblemWriter>();
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            var problem = context.ProblemDetails;
            problem.Instance ??= context.HttpContext.Request.Path;
            problem.Extensions["traceId"] = Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
            var (code, title) = Details(problem.Status ?? 500);
            problem.Extensions.TryAdd("code", code);
            problem.Extensions.TryAdd("errors", new Dictionary<string, string[]>());
            problem.Title ??= title;
        });
        return services;
    }

    public static ProblemDetails Problem(int status, string? code = null, string? title = null,
        IReadOnlyDictionary<string, string[]>? errors = null)
    {
        var (defaultCode, defaultTitle) = Details(status);
        return new ProblemDetails
        {
            Status = status,
            Title = title ?? defaultTitle,
            Extensions = { ["code"] = code ?? defaultCode, ["errors"] = errors ?? new Dictionary<string, string[]>() },
        };
    }

    public static (string Code, string Title) Details(int status) => status switch
    {
        400 => (ApiCodes.BadRequest, "Yêu cầu không hợp lệ"),
        401 => (ApiCodes.Unauthenticated, "Vui lòng đăng nhập"),
        403 => (ApiCodes.Forbidden, "Bạn không có quyền thực hiện thao tác này"),
        404 => (ApiCodes.NotFound, "Không tìm thấy dữ liệu"),
        405 => (ApiCodes.MethodNotAllowed, "Phương thức không được hỗ trợ"),
        409 => (ApiCodes.Conflict, "Dữ liệu có xung đột"),
        413 => (ApiCodes.TooLarge, "Dữ liệu gửi lên vượt quá kích thước cho phép"),
        415 => (ApiCodes.UnsupportedMediaType, "Định dạng dữ liệu không được hỗ trợ"),
        422 => (ApiCodes.ValidationFailed, "Dữ liệu chưa hợp lệ"),
        429 => (ApiCodes.TooManyRequests, "Vui lòng thử lại sau"),
        _ => (ApiCodes.InternalError, "Hệ thống gặp lỗi, vui lòng thử lại"),
    };
}
