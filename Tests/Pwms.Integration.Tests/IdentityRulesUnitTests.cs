using System.Reflection;
using Audit.Application;
using Authentication.Application;
using Authentication.Domain;
using BuildingBlocks.Web;
using Pwms.Persistence;

namespace Pwms.Integration.Tests;

public sealed class IdentityRulesUnitTests
{
    private static readonly SecurityPolicy Policy = new(10, 3, 5, 15, 15, 30, 12);

    [Theory]
    [InlineData("abc1234567", "work", true)]
    [InlineData("abc123456", "work", false)]
    [InlineData("allletters", "work", false)]
    [InlineData("1234567890", "work", false)]
    [InlineData("My-Work2947", "work", false)]
    [InlineData("  Pass1234  ", "work", true)]
    [InlineData("anh1234567", "anh", true)]
    public void Password_policy_checks_composition_and_the_mailbox_name(string password, string mailbox, bool expected) =>
        Assert.Equal(expected, Policy.AcceptsPassword(password, mailbox + "@example.test"));

    [Theory]
    [InlineData("😀.", @"😀\.")]
    [InlineData("𠮷野家", "𠮷野家")]
    [InlineData("が", "が")]
    [InlineData("한국어", "한국어")]
    [InlineData("ที่", "ที่")]
    [InlineData("Đ", "[dđDĐ]")]
    [InlineData("y\u0301", "[yỳýỷỹỵYỲÝỶỸỴ]")]
    public void Search_pattern_changes_only_vietnamese_letters_and_ascii_symbols(string search, string pattern) =>
        Assert.Equal(pattern, SearchPattern.IgnoringAccents(search));

    [Fact]
    public void Lockout_counts_only_the_rolling_window()
    {
        var user = new User { FullName = "Test", Department = "Kho", EmployeeCode = "001", NormalizedEmployeeCode = "001" };
        var now = new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 4; i++) Assert.False(user.RecordFailedLogin(now.AddMinutes(i), Policy));
        Assert.False(user.RecordFailedLogin(now.AddMinutes(16), Policy));
        Assert.Equal(3, user.AccessFailedCount);
        Assert.False(user.RecordFailedLogin(now.AddMinutes(17), Policy));
        Assert.False(user.RecordFailedLogin(now.AddMinutes(18), Policy));
        Assert.False(user.RecordFailedLogin(now.AddMinutes(19), Policy));
        Assert.True(user.RecordFailedLogin(now.AddMinutes(20), Policy));
        Assert.False(user.IsLocked(now.AddMinutes(35)));
    }

    [Fact]
    public void Refresh_state_preserves_rotation_time_and_absolute_expiry()
    {
        var now = DateTimeOffset.UtcNow;
        var token = new RefreshToken { Hash = new byte[32], ExpiresAt = now.AddMinutes(30) };
        Assert.Equal(RefreshDecision.Rotate, token.Decide(now));
        Assert.Equal(RefreshDecision.Invalid, token.Decide(now.AddMinutes(30)));
        token.Rotate(now, Guid.NewGuid());
        Assert.Equal(RefreshDecision.AlreadyRotated, token.Decide(now.AddSeconds(10)));
        Assert.Equal(RefreshDecision.Reused, token.Decide(now.AddSeconds(11)));
    }

    [Theory]
    [InlineData("000002", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData("١٢٣٤٥٦", false)]
    public void Otp_uses_six_ascii_digits_including_leading_zeros(string value, bool valid) =>
        Assert.Equal(valid, RequestRules.IsOtp(value));

    [Theory]
    [InlineData("staff@example.com", true)]
    [InlineData(" first.last+tag@mail.example.com.vn ", true)]
    [InlineData("staff@localhost", false)]
    [InlineData("staff@example", false)]
    [InlineData("staff@example.", false)]
    [InlineData("staff@-example.com", false)]
    [InlineData("staff@example.com, other@example.com", false)]
    [InlineData("first..last@example.com", false)]
    [InlineData(".staff@example.com", false)]
    [InlineData("nhân.viên@example.com", false)]
    [InlineData("\"a b\"@example.com", false)]
    [InlineData("staff@example.com\n", false)]
    [InlineData(null, false)]
    public void Email_needs_a_plain_mailbox_and_a_full_domain(string? value, bool valid) =>
        Assert.Equal(valid, RequestRules.IsEmail(value));

    [Theory]
    [InlineData("0900000001", true)]
    [InlineData("02583123456", true)]
    [InlineData(" 090 000-0001 ", true)]
    [InlineData("+84 (90) 000 0001", true)]
    [InlineData("1", false)]
    [InlineData("090000000", false)]
    [InlineData("090000000123", false)]
    [InlineData("9000000001", false)]
    [InlineData("0900+000001", false)]
    [InlineData("+0900000001", false)]
    [InlineData("+1234567", false)]
    [InlineData("+1234567890123456", false)]
    [InlineData("(((1", false)]
    [InlineData("٠٩٠٠٠٠٠٠٠١", false)]
    [InlineData("0900000001\n", false)]
    public void Phone_needs_a_domestic_or_international_number(string value, bool valid) =>
        Assert.Equal(valid, RequestRules.IsPhone(value));

    [Theory]
    [InlineData(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, ".png")]
    [InlineData(new byte[] { 255, 216, 255 }, ".jpg")]
    [InlineData(new byte[] { 60, 115, 118, 103 }, null)]
    public void Avatar_formats_are_inferred_from_bytes(byte[] data, string? extension) =>
        Assert.Equal(extension, AvatarFormat.Extension(data));

    [Fact]
    public void Error_code_catalog_does_not_repeat_values()
    {
        var values = new[] { typeof(ApiCodes), typeof(IdentityCodes), typeof(AuditCodes) }
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!).ToArray();
        Assert.Equal(values.Length, values.Distinct(StringComparer.Ordinal).Count());
    }
}
