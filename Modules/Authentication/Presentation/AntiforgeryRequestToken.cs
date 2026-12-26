using Authentication.Application.Features.GetAntiforgery;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;

namespace Authentication.Presentation;

internal sealed class AntiforgeryRequestToken(IAntiforgery antiforgery, IHttpContextAccessor context) : IAntiforgeryRequestToken
{
    public string Issue() => antiforgery.GetAndStoreTokens(context.HttpContext!).RequestToken!;
}
