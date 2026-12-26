using System.Reflection;
using Audit.Application;
using Authentication.Application;
using Authentication.Domain;
using BuildingBlocks.Web;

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
    public void Password_policy_checks_only_required_composition(string password, string name, bool expected) =>
        Assert.Equal(expected, Policy.AcceptsPassword(password, name));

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
