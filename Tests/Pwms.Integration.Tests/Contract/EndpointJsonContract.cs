using System.Text;
using System.Text.Json.Nodes;

namespace Pwms.Integration.Tests.Contract;

public abstract partial class EndpointContract
{
    private async Task JsonRequests(ContractEnvironment env, ContractRoute route, bool emailOtp)
    {
        var actor = emailOtp ? "pending" : "contractadmin";
        using var browser = await env.Login(actor);
        var path = env.Path(route);
        var method = new HttpMethod(route.Method);
        var protocol = new (string Name, Func<HttpContent?> Content, int Status, string Code, string[] Fields)[]
        {
            ("malformed JSON", () => new StringContent("{malformed " + ContractAssert.Password,
                Encoding.UTF8, "application/json"), 400, "BAD_REQUEST", ["body"]),
            ("empty body", () => null, 400, "BAD_REQUEST", ["body"]),
            ("wrong content type", () => new StringContent("{}", Encoding.UTF8, "text/plain"),
                415, "UNSUPPORTED_MEDIA_TYPE", ["body"]),
            ("null body", () => new StringContent("null", Encoding.UTF8, "application/json"), 400, "BAD_REQUEST", ["body"]),
            ("JSON array instead of object", () => new StringContent("[]", Encoding.UTF8, "application/json"),
                400, "BAD_REQUEST", ["body"])
        };
        foreach (var item in protocol)
            await Case(item.Name, async () =>
            {
                var csrf = await browser.Csrf();
                using var response = await browser.Request(method, path, item.Content(), csrf);
                await ContractAssert.Problem(response, item.Status, item.Code, item.Fields, csrf);
            });

        var resetToken = route.Path == "/auth/reset-password" ? await ValidResetToken(env) : null;
        foreach (var item in JsonCases.For(route))
        {
            if (item.Status < 400 && item.Status != 204) continue;
            await Case($"{item.Field}: {item.Label}", async () =>
            {
                using var client = route.Access == AccessLevel.Public ? env.Browser() : null;
                var body = env.Json(route);
                var keyPath = item.Field.Split('.');
                var node = keyPath.Length == 2 ? body[keyPath[0]]!.AsObject() : body;
                if (item.Omit) node.Remove(keyPath[^1]);
                else node[keyPath[^1]] = item.Value?.DeepClone();
                if (resetToken is not null && item.Field != "resetToken") body["resetToken"] = resetToken;
                var fields = item.Code is "INVALID_CREDENTIALS" or "INVALID_RESET_TOKEN" ? [] : new List<string> { item.Field };
                if (item.Field == "newPassword" && item.Status == 422 && item.Code == "PASSWORD_POLICY")
                {
                    body["confirmPassword"] = item.Value?.DeepClone();
                    if (item.Value is null || item.Value.GetValue<string>() == "") fields.Add("confirmPassword");
                }
                if (item.Field.EndsWith("Ids", StringComparison.Ordinal) && item.Status == 400)
                {
                    if (item.Label is "null entry" or "invalid GUID") fields[0] += "[0]";
                }
                string? submitted = Secret(item.Field, item.Value);
                var sender = client ?? browser;
                var csrf = await sender.Csrf();
                using var response = await sender.Request(method, path, System.Net.Http.Json.JsonContent.Create(body), csrf);
                if (item.Status == 204) await ContractAssert.Success(response, 204);
                else await ContractAssert.Problem(response, item.Status, item.Code, fields.ToArray(),
                    [csrf, submitted ?? "", .. SubmittedSecrets(body)]);
            });
        }
    }

    internal static async Task<string> ValidResetToken(ContractEnvironment env)
    {
        const string email = "contractstaff@example.test";
        using var client = env.Browser();
        using var request = await client.Write(HttpMethod.Post, "/auth/forgot-password", new { email });
        await ContractAssert.Success(request, 204);
        var otp = ContractAssert.ExtractOtp(await env.Identity.Mail.WaitFor(email, "Mã đặt lại"));
        using var verified = await client.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp });
        return (await ContractAssert.Success(verified, 200)).GetProperty("resetToken").GetString()!;
    }

    private static IEnumerable<string> SubmittedSecrets(JsonObject body) => body
        .Select(p => Secret(p.Key, p.Value)).Where(value => value is not null).Cast<string>();

    private static string? Secret(string key, JsonNode? value) =>
        key is "otp" or "code" or "password" or "newPassword" or "currentPassword" or "confirmPassword" or "resetToken"
        && value is JsonValue token && token.TryGetValue<string>(out var text) ? text : null;
}
