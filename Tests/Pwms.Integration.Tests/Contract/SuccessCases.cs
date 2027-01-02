using System.Text.Json;

namespace Pwms.Integration.Tests.Contract;

internal static partial class SuccessCases
{
    public static Task Run(ContractEnvironment env, ContractRoute route, TestBrowser admin) => route.Path.Split('/')[1] switch
    {
        "auth" => Auth(env, route),
        "profile" => Profile(env, route),
        "users" => Users(env, route, admin),
        "roles" or "permissions" => Roles(env, route, admin),
        _ => Oversight(env, route, admin)
    };

    private static async Task Auth(ContractEnvironment env, ContractRoute route)
    {
        const string staff = "contractstaff";
        var api = env.Identity;
        using var anonymous = env.Browser();
        switch (route.Path)
        {
            case "/auth/antiforgery":
            {
                using var response = await env.Send(anonymous, route);
                Assert.True(response.Headers.CacheControl?.NoStore);
                var token = (await ContractAssert.Success(response, 200)).GetProperty("requestToken").GetString();
                Assert.False(string.IsNullOrWhiteSpace(token));
                Assert.Contains(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("__Host-pwms-csrf=") &&
                    value.Contains("secure", StringComparison.OrdinalIgnoreCase) &&
                    value.Contains("httponly", StringComparison.OrdinalIgnoreCase));
                break;
            }
            case "/auth/password-policy":
            {
                using var response = await env.Send(anonymous, route);
                var view = await ContractAssert.Success(response, 200);
                // Nothing else of the security settings may leave without a login.
                Assert.Equal(["minLength"], view.EnumerateObject().Select(field => field.Name));
                Assert.Equal(10, view.GetProperty("minLength").GetInt32());
                break;
            }
            case "/auth/login":
            case "/auth/refresh":
            case "/auth/logout":
            {
                using var browser = route.Path == "/auth/login" ? env.Browser() : await env.Login(staff);
                var previous = browser.Cookie(TestBrowser.RefreshCookie);
                using var response = await env.Send(browser, route);
                var view = await ContractAssert.Success(response, route.Status);
                var actor = ("user", (object)env.UserId);
                if (route.Status == 204)
                {
                    Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE user_id=@user AND revoked_at IS NOT NULL", actor));
                    Assert.Empty(browser.Cookie(TestBrowser.AccessCookie));
                    Assert.Empty(browser.Cookie(TestBrowser.RefreshCookie));
                }
                else
                {
                    Assert.True(response.Headers.CacheControl?.NoStore);
                    Assert.True(view.GetProperty("emailConfirmed").GetBoolean());
                    var expires = view.GetProperty("accessExpiresAt").GetDateTimeOffset();
                    Assert.InRange(expires - api.Clock.GetUtcNow(), TimeSpan.FromMinutes(4.5), TimeSpan.FromMinutes(5));
                    Assert.NotEqual(previous, browser.Cookie(TestBrowser.RefreshCookie));
                    Assert.NotEmpty(browser.Cookie(TestBrowser.AccessCookie));
                    Assert.Equal(route.Path.EndsWith("/refresh") ? 2L : 1L, await api.Sql("""
                        SELECT count(*) FROM iam.refresh_tokens t JOIN iam.user_sessions s ON s.id=t.session_id WHERE s.user_id=@user
                        """, actor));
                    var cookies = response.Headers.GetValues("Set-Cookie").ToArray();
                    Assert.Contains(cookies, value => CookieFlags(value, TestBrowser.AccessCookie, "/", "lax"));
                    Assert.Contains(cookies, value => CookieFlags(value, TestBrowser.RefreshCookie, "/api/v1/auth", "strict"));
                }
                break;
            }
            case "/auth/email-verification/send":
            case "/auth/email-verification/confirm":
            {
                var user = await api.SeedUser("emailsetup", "WAREHOUSE_STAFF", confirmed: false);
                using var browser = await env.Login("emailsetup");
                const string email = "emailsetup@example.test";
                var otp = ContractAssert.ExtractOtp(await api.Mail.WaitFor(email, "Mã xác thực email"));
                if (route.Path.EndsWith("/send"))
                {
                    api.Clock.Advance(TimeSpan.FromSeconds(61));
                    using var response = await env.Send(browser, route);
                    await ContractAssert.Success(response, 204);
                    await api.Mail.WaitFor(email, "Mã xác thực email", 2);
                    Assert.Equal(2L, await api.Sql("SELECT count(*) FROM iam.email_otps WHERE user_id=@id AND purpose='VERIFY_EMAIL'", ("id", user)));
                }
                else
                {
                    using var response = await env.Send(browser, route, body: ContractEnvironment.Parse(new { otp = $" {otp} " }));
                    await ContractAssert.Success(response, 204);
                    Assert.Equal(true, await api.Sql("SELECT email_confirmed FROM iam.users WHERE id=@id", ("id", user)));
                    Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.email_otps WHERE user_id=@id AND invalidated_at IS NULL", ("id", user)));
                }
                break;
            }
            case "/auth/login/verify":
            case "/auth/login/resend-code":
            case "/auth/login/authenticator":
            case "/auth/login/authenticator/confirm":
                await LoginStep(env, route, anonymous);
                break;
            case "/auth/two-step":
            case "/auth/two-step/devices":
            case "/auth/two-step/devices/{id}":
            case "/auth/two-step/recovery-codes":
                await TwoStep(env, route, anonymous);
                break;
            default:
                await Recovery(env, route, anonymous);
                break;
        }
    }

    private static async Task LoginStep(ContractEnvironment env, ContractRoute route, TestBrowser browser)
    {
        const string subject = "Mã đăng nhập";
        var api = env.Identity;
        var name = route.Path.Contains("authenticator") ? "contractadmin" : "contractstaff";
        var email = name + "@example.test";
        using (var login = await browser.Login(name)) await ContractAssert.Problem(login, 403, "MFA_REQUIRED", []);
        var code = ContractAssert.ExtractOtp(await api.Mail.WaitFor(email, subject));
        if (route.Path.EndsWith("/resend-code"))
        {
            api.Clock.Advance(TimeSpan.FromSeconds(61));
            using var resent = await env.Send(browser, route);
            await ContractAssert.Success(resent, 204);
            Assert.NotEqual(code, ContractAssert.ExtractOtp(await api.Mail.WaitFor(email, subject, 2)));
            return;
        }

        var first = route.Path.EndsWith("/confirm") ? ContractRoutes.Find("POST", "/auth/login/authenticator") : route;
        using var response = await env.Send(browser, first, body: ContractEnvironment.Parse(new { code = $" {code.ToLowerInvariant()} " }));
        var view = await ContractAssert.Success(response, 200);
        Assert.True(response.Headers.CacheControl?.NoStore);
        if (route.Path.EndsWith("/authenticator"))
        {
            var secret = view.GetProperty("secret").GetString()!;
            Assert.StartsWith("otpauth://totp/2TY:contractadmin%40example.test?secret=" + secret, view.GetProperty("setupUri").GetString());
            Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.user_sessions"));
            return;
        }
        if (route.Path.EndsWith("/confirm"))
        {
            var app = Authentication.Domain.Totp.Code(view.GetProperty("secret").GetString()!, api.Clock.GetUtcNow());
            using var confirmed = await env.Send(browser, route, body: ContractEnvironment.Parse(new { code = app }));
            view = await ContractAssert.Success(confirmed, 200);
            Assert.Equal(10, view.GetProperty("recoveryCodes").GetArrayLength());
        }
        Assert.True(view.GetProperty("emailConfirmed").GetBoolean());
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE revoked_at IS NULL"));
        Assert.Empty(browser.Cookie("__Secure-pwms-login"));
        using var profile = await browser.Get("/profile");
        await ContractAssert.Success(profile, 200);
    }

    private static async Task TwoStep(ContractEnvironment env, ContractRoute route, TestBrowser browser)
    {
        var api = env.Identity;
        if (route.Path.EndsWith("/recovery-codes"))
        {
            // Linking the app leaves this browser signed in.
            using var login = await browser.Login("contractadmin");
            var mailed = ContractAssert.ExtractOtp(await api.Mail.WaitFor("contractadmin@example.test", "Mã đăng nhập"));
            var setup = await ContractAssert.Success(
                await browser.Write(HttpMethod.Post, "/auth/login/authenticator", new { code = mailed }), 200);
            var secret = setup.GetProperty("secret").GetString()!;
            string App() => Authentication.Domain.Totp.Code(secret, api.Clock.GetUtcNow());
            await ContractAssert.Success(await browser.Write(HttpMethod.Post, "/auth/login/authenticator/confirm", new { code = App() }), 200);
            api.Clock.Advance(TimeSpan.FromSeconds(60));
            using var replaced = await env.Send(browser, route, body: ContractEnvironment.Parse(new { code = $" {App()} " }));
            var codes = await ContractAssert.Success(replaced, 200);
            Assert.True(replaced.Headers.CacheControl?.NoStore);
            Assert.Equal(10, codes.GetProperty("recoveryCodes").GetArrayLength());
            Assert.Equal(10L, await api.Sql("SELECT count(*) FROM iam.recovery_codes"));
            return;
        }

        using (var login = await browser.Login("contractstaff")) await ContractAssert.Problem(login, 403, "MFA_REQUIRED", []);
        var code = ContractAssert.ExtractOtp(await api.Mail.WaitFor("contractstaff@example.test", "Mã đăng nhập"));
        await ContractAssert.Success(await browser.Write(HttpMethod.Post, "/auth/login/verify", new { code, rememberDevice = true }), 200);
        var device = (Guid)(await api.Sql("SELECT id FROM iam.trusted_devices"))!;
        using var response = await env.Send(browser, route, env.Path(route, device.ToString()));
        var view = await ContractAssert.Success(response, route.Status);
        if (route.Method == "GET")
        {
            Assert.Equal("EMAIL", view.GetProperty("method").GetString());
            Assert.Equal(JsonValueKind.Null, view.GetProperty("recoveryCodesLeft").ValueKind);
            var item = Assert.Single(view.GetProperty("devices").EnumerateArray());
            Assert.Equal(device, item.GetProperty("id").GetGuid());
            Assert.True(item.GetProperty("isCurrent").GetBoolean());
            return;
        }
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.trusted_devices"));
    }

    private static bool CookieFlags(string value, string name, string path, string sameSite)
    {
        var parts = value.Split(';', StringSplitOptions.TrimEntries);
        return parts[0].StartsWith(name + "=", StringComparison.Ordinal) &&
            new[] { "secure", "httponly", $"path={path}", $"samesite={sameSite}" }
                .All(part => parts.Contains(part, StringComparer.OrdinalIgnoreCase));
    }

    private static async Task Recovery(ContractEnvironment env, ContractRoute route, TestBrowser browser)
    {
        const string email = "contractstaff@example.test";
        var api = env.Identity;
        using var request = await browser.Write(HttpMethod.Post, "/auth/forgot-password", new { email });
        await ContractAssert.Success(request, 204);
        var otp = ContractAssert.ExtractOtp(await api.Mail.WaitFor(email, "Mã đặt lại"));
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.email_otps WHERE purpose='RESET_PASSWORD'"));
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.email_otps WHERE protected_code=@otp", ("otp", otp)));
        if (route.Path == "/auth/forgot-password") return;

        using var verification = await browser.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp });
        var view = await ContractAssert.Success(verification, 200);
        Assert.True(verification.Headers.CacheControl?.NoStore);
        var resetToken = view.GetProperty("resetToken").GetString()!;
        Assert.Matches("^[A-Fa-f0-9]{64}$", resetToken);
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.password_reset_tokens WHERE user_id=@id AND octet_length(hash)=32", ("id", env.UserId)));
        if (route.Path.EndsWith("/verify-otp")) return;

        using var oldSession = await env.Login("contractstaff");
        var body = ContractEnvironment.Parse(new { resetToken, newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword });
        using var response = await env.Send(browser, route, body: body);
        await ContractAssert.Success(response, 204);
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.password_reset_tokens WHERE invalidated_at IS NULL"));
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.password_history WHERE user_id=@id", ("id", env.UserId)));
        using var stale = await oldSession.Get("/profile");
        await ContractAssert.Problem(stale, 401, "UNAUTHENTICATED", []);
        using var active = await browser.Login("contractstaff", ContractAssert.NewPassword);
        await ContractAssert.Success(active, 200);
    }

    private static void User(JsonElement view, Guid id, int version)
    {
        Assert.Equal(id, view.GetProperty("id").GetGuid());
        Assert.Equal(version, view.GetProperty("version").GetInt32());
        Assert.False(view.TryGetProperty("passwordHash", out _));
        Assert.False(view.TryGetProperty("temporaryPassword", out _));
    }
}
