using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Pwms.Integration.Tests.Contract;

public sealed class TransportContract(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData("PUT", "/profile/avatar", "oversized.png", "image/png")]
    [InlineData("POST", "/users/import", "oversized.xlsx", ContractEnvironment.Spreadsheet)]
    public async Task Oversized_multipart_returns_a_readable_problem_over_Kestrel(
        string method, string path, string fileName, string mediaType)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await using var factory = api.Factory.WithWebHostBuilder(host => host.ConfigureServices(services =>
        {
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            services.AddSingleton<IStartupFilter, LoopbackHttps>();
        }));
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        factory.StartServer();
        var listener = Assert.Single(factory.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        using var transport = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false
        })
        {
            BaseAddress = new Uri(listener)
        };
        using var browser = new TestBrowser(new HttpClient(new LoopbackTransport(transport))
        {
            BaseAddress = new Uri("https://localhost")
        });
        using var login = await browser.Login("admin");
        await ContractAssert.Success(login, 200);

        using var response = await browser.Request(new HttpMethod(method), path,
            ContractEnvironment.Upload(new byte[3 * 1024 * 1024], fileName, mediaType), await browser.Csrf());
        await ContractAssert.Problem(response, 413, "PAYLOAD_TOO_LARGE", []);
    }

    [Theory]
    [InlineData("PUT", "/profile/avatar")]
    [InlineData("POST", "/users/import")]
    public async Task CSRF_header_is_required_even_with_a_valid_form_token(string method, string path)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        var csrf = await admin.Csrf();
        using var content = path == "/users/import" ? ContractEnvironment.Workbook()
            : ContractEnvironment.Upload(ContractEnvironment.Png, "avatar.png", "image/png");
        content.Add(new StringContent(csrf), "__RequestVerificationToken");
        using var response = await admin.Request(new HttpMethod(method), path, content);
        await ContractAssert.Problem(response, 400, "ANTIFORGERY_FAILED", [], csrf);
    }

    private sealed class LoopbackHttps : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, continuation) =>
            {
                // Keep HTTPS cookie semantics while exercising Kestrel's real HTTP body reader.
                context.Request.Scheme = "https";
                await continuation();
            });
            next(app);
        };
    }

    private sealed class LoopbackTransport(HttpClient client) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var original = request.RequestUri!;
            using var forwarded = new HttpRequestMessage(request.Method, new Uri(client.BaseAddress!, original.PathAndQuery))
            {
                Content = request.Content
            };
            foreach (var header in request.Headers) forwarded.Headers.TryAddWithoutValidation(header.Key, header.Value);
            try
            {
                return await client.SendAsync(forwarded, HttpCompletionOption.ResponseContentRead, cancellationToken);
            }
            finally
            {
                forwarded.Content = null;
            }
        }
    }
}
