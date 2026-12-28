using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Web;

[AttributeUsage(AttributeTargets.Method)]
public sealed class ValidationErrorCodeAttribute(string code, string title) : Attribute
{
    public string Code { get; } = code;
    public string Title { get; } = title;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class SilentValidationFailureAttribute : Attribute;

internal sealed class RequestValidationFilter(IProblemDetailsService problems, RequestValidator validator) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext;
        if (!context.ModelState.IsValid)
        {
            var status = BindingStatus(context.ModelState, request.Request);
            await Reject(context, ApiProblemExtensions.Problem(status, errors: BindingErrors(context)));
            return;
        }

        var failures = new List<ValidationFailure>();
        foreach (var value in context.ActionArguments.Values.Where(v => v is not null and not CancellationToken))
            failures.AddRange(await validator.ValidateAsync(value!, request.RequestAborted));
        if (failures.Count > 0)
        {
            if (context.ActionDescriptor.EndpointMetadata.OfType<SilentValidationFailureAttribute>().Any())
                context.Result = new NoContentResult();
            else
                await Reject(context, ValidationProblem(failures, context.ActionDescriptor.EndpointMetadata.OfType<ValidationErrorCodeAttribute>().SingleOrDefault()));
            return;
        }

        await next();
    }

    internal static ProblemDetails ValidationProblem(IEnumerable<ValidationFailure> failures, ValidationErrorCodeAttribute? error = null) =>
        ApiProblemExtensions.Problem(422, error?.Code, error?.Title, errors: failures.GroupBy(e => Field(e.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray()));

    private async Task Reject(ActionExecutingContext context, ProblemDetails problem)
    {
        context.Result = new EmptyResult();
        context.HttpContext.Response.StatusCode = problem.Status!.Value;
        await problems.WriteAsync(new ProblemDetailsContext { HttpContext = context.HttpContext, ProblemDetails = problem });
    }

    private static int BindingStatus(ModelStateDictionary modelState, HttpRequest request)
    {
        var exceptions = modelState.Values.SelectMany(v => v.Errors).Select(e => e.Exception?.GetBaseException()).ToArray();
        if (exceptions.OfType<BadHttpRequestException>().FirstOrDefault() is { } failure) return failure.StatusCode;
        var canHaveBody = request.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody;
        return canHaveBody != false && exceptions.Any(e => e is UnsupportedContentTypeException) ? 415 : 400;
    }

    private static Dictionary<string, string[]> BindingErrors(ActionExecutingContext context)
    {
        var bodyParameters = context.ActionDescriptor.Parameters.Where(p => p.BindingInfo?.BindingSource == BindingSource.Body)
            .Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var entries = context.ModelState.Where(e => e.Value!.Errors.Count > 0).ToArray();
        var hasSpecificError = entries.Any(e => !bodyParameters.Contains(e.Key));

        return entries.Where(e => !hasSpecificError || !bodyParameters.Contains(e.Key))
            .GroupBy(e => bodyParameters.Contains(e.Key) ? "body" : Field(e.Key), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, _ => new[] { "Giá trị không hợp lệ hoặc bị thiếu" }, StringComparer.OrdinalIgnoreCase);
    }

    private static string Field(string name)
    {
        var path = name.TrimStart('$', '.');
        return path.Length == 0 ? "body"
            : string.Join('.', path.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));
    }
}
