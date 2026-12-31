using Authentication.Application;
using Authentication.Domain;
using Microsoft.Extensions.Configuration;

namespace Pwms.Integration.Tests;

public sealed class SignInRulesUnitTests
{
    // The key and the codes of RFC 6238 appendix B, cut to the last 6 digits.
    private const string RfcSecret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    [InlineData(20000000000, "353130")]
    public void Authenticator_codes_match_the_published_examples(long seconds, string expected) =>
        Assert.Equal(expected, Totp.Code(RfcSecret, DateTimeOffset.FromUnixTimeSeconds(seconds)));

    [Fact]
    public void Authenticator_code_allows_one_step_of_clock_drift_and_works_once()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var code = Totp.Code(RfcSecret, now);
        var step = Totp.Match(RfcSecret, code, now, null);

        Assert.NotNull(step);
        Assert.Equal(step, Totp.Match(RfcSecret, code, now.AddSeconds(30), null));
        Assert.Equal(step, Totp.Match(RfcSecret, code, now.AddSeconds(-30), null));
        Assert.Null(Totp.Match(RfcSecret, code, now.AddSeconds(60), null));
        Assert.Null(Totp.Match(RfcSecret, code, now.AddSeconds(-60), null));
        Assert.Null(Totp.Match(RfcSecret, code, now, step));
        Assert.Null(Totp.Match(RfcSecret, code, now, step + 1));
    }

    [Theory]
    [InlineData("a7k2m9pq")]
    [InlineData(" A7K2-M9PQ ")]
    [InlineData("a7k2 m9pq")]
    [InlineData("A-7-K-2-M-9-P-Q")]
    public void Mailed_code_ignores_case_spaces_and_hyphens(string input) => Assert.Equal("A7K2M9PQ", MailCode.Read(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("A7K2M9P")]
    [InlineData("A7K2M9PQR")]
    [InlineData("A7K2M9P0")]
    [InlineData("A7K2M9PO")]
    [InlineData("A7K2M9PI")]
    [InlineData("A7K2_M9PQ")]
    public void Mailed_code_rejects_other_text(string? input) => Assert.Null(MailCode.Read(input));

    [Fact]
    public void Mailed_code_can_be_read_back_from_its_shown_form()
    {
        var code = MailCode.New();
        Assert.Matches("^[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}$", MailCode.Show(code));
        Assert.Equal(code, MailCode.Read(MailCode.Show(code)));
    }

    [Theory]
    [InlineData("Password123", true)]
    [InlineData("P@ssw0rd123!", true)]
    [InlineData("Matkhau@2026", true)]
    [InlineData("1qaz2wsx3edc", true)]
    [InlineData("Qwerty123456", true)]
    [InlineData("Admin@123456", true)]
    [InlineData("Example-Password320", false)]
    [InlineData("Kho-Lanh-2748", false)]
    [InlineData("tau vao cang 7", false)]
    public void Common_passwords_are_recognised_with_digits_and_symbols(string password, bool common) =>
        Assert.Equal(common, CommonPasswords.Contains(password));

    [Theory]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData("::ffff:203.0.113.9", "203.0.113.9")]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:bbbb::9", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::1", "2001:db8:1:3::/64")]
    [InlineData(null, "unknown")]
    public void Failures_are_counted_per_IPv4_address_or_IPv6_network(string? ip, string expected) =>
        Assert.Equal(expected, ClientAddress.Group(ip));

    [Theory]
    [InlineData("Security:TwoStepLogin", "false")]
    [InlineData("Security:TurnstileSecretKey", "")]
    [InlineData("Security:DataProtectionKeysPath", "")]
    public void Server_refuses_to_start_without_a_protection_outside_development(string key, string value)
    {
        var complete = new Dictionary<string, string?>
        {
            ["Security:TurnstileSecretKey"] = "secret", ["Security:DataProtectionKeysPath"] = "keys"
        };
        Assert.True(SignInProtection.Read(Config(complete), isDevelopment: false).TwoStep);

        complete[key] = value;
        var error = Assert.Throws<InvalidOperationException>(() => SignInProtection.Read(Config(complete), isDevelopment: false));
        Assert.Contains(key, error.Message);
        SignInProtection.Read(Config(complete), isDevelopment: true);
    }

    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    [Fact]
    public void Settings_saved_before_the_new_fields_existed_get_the_defaults()
    {
        const string old = """
            {"passwordMinLength":12,"passwordHistoryCount":3,"failedLoginLimit":5,"failedLoginWindowMinutes":15,"lockoutMinutes":15,"sessionIdleMinutes":30,"sessionMaxHours":12}
            """;
        var policy = SecurityRevision.ReadPolicy(new Setting(Guid.NewGuid(), SecurityRevision.Key, 1, old, "test", null, DateTimeOffset.UtcNow));
        Assert.Equal(new SecurityPolicy(12, 3, 5, 15, 15, 30, 12, 100, 30, 15, false, 5, 15, 10, 30), policy);
    }

    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0) AppleWebKit/537.36 Chrome/131.0 Safari/537.36 Edg/131.0", "Edge trên Windows")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Version/18.0 Safari/604.1", "Safari trên iPhone")]
    [InlineData("curl/8", "không rõ")]
    [InlineData(null, "không rõ")]
    public void Mails_name_the_device_in_plain_words(string? agent, string expected) => Assert.Equal(expected, NoticeText.Device(agent));

    [Fact]
    public void Setup_link_escapes_the_address() =>
        Assert.StartsWith("otpauth://totp/2TY:a%2Bb%40example.test?secret=", Totp.SetupUri(Totp.NewSecret(), "a+b@example.test"));
}
