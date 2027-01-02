using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pwms.Integration.Tests.Contract;

internal static class ContractAssert
{
    public const string Password = "Example-Password320";
    public const string NewPassword = "ReplacementPass703";
    public const string Otp = "731268";
    public const string MailCode = "A7K2-M9PQ";
    public static readonly string InvalidToken = new('e', 64);

    public static async Task<JsonElement> Problem(HttpResponseMessage response, int status, string code,
        string[] fields, params string[] secrets)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(raw);
        var problem = document.RootElement;
        Assert.Equal(status, problem.GetProperty("status").GetInt32());
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        Vietnamese(problem.GetProperty("title").GetString());
        var errors = problem.GetProperty("errors").EnumerateObject().ToArray();
        Assert.Equal(fields.Order(), errors.Select(error => error.Name).Order());
        foreach (var error in errors)
        {
            Assert.NotEmpty(error.Value.EnumerateArray());
            foreach (var message in error.Value.EnumerateArray()) Vietnamese(message.GetString());
        }

        AssertNoSecrets(problem, secrets.Append(Password).Append(NewPassword).Append(InvalidToken));
        return problem.Clone();
    }

    public static void Vietnamese(string? value)
    {
        Assert.False(string.IsNullOrWhiteSpace(value));
        // Any tone or vowel mark, or đ. A fixed list of letters missed ones like the ậ in "Nhập email".
        var letters = value!.Normalize(NormalizationForm.FormD);
        Assert.True(letters.Any(c => CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) ||
            letters.Contains('đ') || letters.Contains('Đ'), $"Not Vietnamese: {value}");
        Assert.DoesNotMatch("(?i)must be|is required|invalid value|unexpected character|could not be converted", value);
    }

    public static void AssertNoSecrets(JsonElement value, IEnumerable<string> secrets)
    {
        var secretValues = secrets.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToArray();
        foreach (var item in Strings(value))
            foreach (var secret in secretValues)
                Assert.False(item.Contains(secret, StringComparison.Ordinal), "A response included a submitted secret.");
    }

    private static IEnumerable<string> Strings(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString()!],
        JsonValueKind.Object => value.EnumerateObject().SelectMany(p => Strings(p.Value).Prepend(p.Name)),
        JsonValueKind.Array => value.EnumerateArray().SelectMany(Strings),
        _ => []
    };

    public static async Task<JsonElement> Success(HttpResponseMessage response, int status)
    {
        Assert.Equal(status, (int)response.StatusCode);
        if (status == 204)
        {
            Assert.Empty(await response.Content.ReadAsByteArrayAsync());
            return default;
        }
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static void Page(JsonElement json, int page = 1, int pageSize = 25)
    {
        Assert.Equal(page, json.GetProperty("page").GetInt32());
        Assert.Equal(pageSize, json.GetProperty("pageSize").GetInt32());
        Assert.InRange(json.GetProperty("items").GetArrayLength(), 0, pageSize);
        Assert.True(json.GetProperty("totalCount").GetInt32() >= json.GetProperty("items").GetArrayLength());
    }

    public static void RetryAfter(HttpResponseMessage response) =>
        Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero, "Expected a positive Retry-After delta.");

    public static string ExtractOtp(string message) => TestBrowser.MailedCode(message);
}
