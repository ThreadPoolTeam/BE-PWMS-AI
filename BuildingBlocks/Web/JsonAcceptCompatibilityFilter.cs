using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BuildingBlocks.Web;

internal sealed class JsonAcceptCompatibilityFilter : IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var headers = context.HttpContext.Request.GetTypedHeaders();
        var accepted = headers.Accept;
        var aliases = accepted.Where(media => string.Equals(media.MediaType.Value, "application/problem+json",
            StringComparison.OrdinalIgnoreCase)).ToArray();
        if (aliases.Length == 0) return;

        // Problem details have their own writer. Successful responses use the normal JSON formatter.
        foreach (var alias in aliases) alias.MediaType = "application/json";
        headers.Accept = accepted;
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
