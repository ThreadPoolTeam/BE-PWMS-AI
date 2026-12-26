using System.Net;
using System.Text;
using Audit;
using Authentication;
using Authentication.Presentation;
using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Pwms.Persistence;
using Scalar.AspNetCore;

var createAdmin = args is ["create-admin", ..];
if (createAdmin)
{
    Console.InputEncoding = new UTF8Encoding(false);
    Console.OutputEncoding = new UTF8Encoding(false);
}

var builder = WebApplication.CreateBuilder(createAdmin ? args[1..] : args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddApiProblems();
builder.Services.AddControllers().AddRequestValidation();
builder.Services.AddOpenApi();
builder.Services.AddPersistence(builder.Configuration);
builder.Services.AddAuditModule();
builder.Services.AddAuthenticationModule(builder.Configuration);
var proxies = builder.Configuration.GetSection("Security:TrustedProxies").Get<string[]>() ?? [];
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    foreach (var value in proxies)
        options.KnownProxies.Add(IPAddress.Parse(value));
});

var app = builder.Build();
if (createAdmin)
{
    Environment.ExitCode = await CreateAdminCommand.Run(app.Services, app.Configuration, Console.In, Console.Out, Console.Error);
    await app.DisposeAsync();
    return;
}

if (proxies.Length > 0) app.UseForwardedHeaders();
app.UseExceptionHandler(new ExceptionHandlerOptions { SuppressDiagnosticsCallback = _ => true });
app.UseStatusCodePages(async context =>
{
    var http = context.HttpContext;
    await http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
    {
        HttpContext = http,
        ProblemDetails = ApiProblemExtensions.Problem(http.Response.StatusCode),
    });
});
app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseMiddleware<CsrfProtectionMiddleware>();
app.UseAccountSetupGate();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference().AllowAnonymous();
}

app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.Run();
