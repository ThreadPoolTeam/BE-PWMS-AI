using System.Reflection;
using Audit.Application;
using Authentication.Application;
using Authentication.Domain;
using BuildingBlocks.Web;
using FluentValidation;
using Pwms.Persistence;

namespace Pwms.Integration.Tests;

public sealed class IdentityRulesUnitTests
{
    private static readonly SecurityPolicy Policy = new(10, 3, 5, 15, 15, 30, 12);

    [Theory]
    [InlineData("kiwi123456", "work", true)]
    [InlineData("kiwi12345", "work", false)]
    [InlineData("allletters", "work", false)]
    [InlineData("1234567890", "work", false)]
    [InlineData("My-Work2947", "work", false)]
    [InlineData("  Kiwi1234  ", "work", true)]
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
    [InlineData("0905123456", "+84905123456")]
    [InlineData(" 090 512-3456 ", "+84905123456")]
    [InlineData("(0258) 3123 456", "+842583123456")]
    [InlineData("+84 905 123 456", "+84905123456")]
    [InlineData("+81 90 1234 5678", "+819012345678")]
    [InlineData("+1 415 555 2671", "+14155552671")]
    [InlineData("0900010000", "+84900010000")]
    [InlineData("0900020000", "+84900020000")]
    [InlineData("0900123456", "+84900123456")]
    [InlineData("0909991002", "+84909991002")]
    [InlineData("0987654123", "+84987654123")]
    [InlineData("0900000000", "+84900000000")]
    [InlineData("0900000001", "+84900000001")]
    [InlineData("0900991855", "+84900991855")]
    [InlineData("0000000000", null)]
    [InlineData("0123456789", null)]
    [InlineData("090512345", null)]
    [InlineData("09051234567", null)]
    [InlineData("+84123456", null)]
    [InlineData("+84 (0) 905 123 456", "+84905123456")]
    [InlineData("1900 1234", null)]
    [InlineData("1800 1234", null)]
    [InlineData("+1 123", null)]
    [InlineData("0905+123456", null)]
    [InlineData("0905 123 456 ext 12", null)]
    [InlineData("1-800-FLOWERS", null)]
    [InlineData("٠٩٠٥١٢٣٤٥٦", null)]
    [InlineData("0905123456\n", null)]
    [InlineData("(((1", null)]
    [InlineData("", null)]
    public void Phone_is_a_real_number_stored_in_international_form(string value, string? stored) =>
        Assert.Equal(stored, RequestRules.NormalizePhone(value));

    [Theory]
    [InlineData("905123456", "thiếu số 0 đầu")]
    [InlineData("0905 12", "Số điện thoại không đúng")]
    public void Phone_message_explains_a_missing_leading_zero(string value, string message)
    {
        var validator = new InlineValidator<Holder>();
        validator.RuleFor(x => x.Value).Phone();
        Assert.Contains(message, Assert.Single(validator.Validate(new Holder(value)).Errors).ErrorMessage);
    }

    [Theory]
    [InlineData("Nguyễn Văn An", true)]
    [InlineData("Đặng Thị Ánh-Hồng", true)]
    [InlineData("O'Brien", true)]
    [InlineData("O’Brien", true)]
    [InlineData("Lê V. Bình", true)]
    [InlineData("Ünal Yılmaz", true)]
    [InlineData("山田 太郎", true)]
    [InlineData("𠮷野 家", true)]
    [InlineData("Nguyễn", true)]
    [InlineData("An123", false)]
    [InlineData("12345", false)]
    [InlineData("@@@###", false)]
    [InlineData("A", false)]
    [InlineData("-An", false)]
    [InlineData("Nguyễn 😀", false)]
    [InlineData("An​Bình", false)]
    [InlineData("<b>An</b>", false)]
    [InlineData("Nguyễn\tAn", false)]
    [InlineData("Nguyễn\nAn", false)]
    [InlineData("   ", false)]
    public void Person_name_needs_letters(string value, bool valid) =>
        Assert.Equal(valid, RequestRules.IsPersonName(value));

    [Theory]
    [InlineData("Kho CFS 1", true)]
    [InlineData("Kế toán & Tài chính", true)]
    [InlineData("Vận hành/Khai thác (ca 2)", true)]
    [InlineData("12345", false)]
    [InlineData("@@@", false)]
    [InlineData("---", false)]
    [InlineData("Kho#1", false)]
    [InlineData("Kho 😀", false)]
    public void Department_needs_a_letter(string value, bool valid) =>
        Assert.Equal(valid, RequestRules.IsDepartment(value));

    [Theory]
    [InlineData("NV001", true)]
    [InlineData("nv.an", true)]
    [InlineData("CFS-01_A", true)]
    [InlineData("7", true)]
    [InlineData(".", false)]
    [InlineData("-NV", false)]
    [InlineData("NV01.", false)]
    [InlineData("NV 01", false)]
    [InlineData("NVĐ01", false)]
    public void Code_starts_and_ends_with_a_letter_or_digit(string value, bool valid) =>
        Assert.Equal(valid, RequestRules.IsCode(value, 32));

    [Theory]
    [InlineData("  Kho   CFS  ", "Kho CFS")]
    [InlineData("Nguyễn	Văn", "Nguyễn Văn")]
    public void Text_is_trimmed_joined_and_composed(string value, string cleaned) =>
        Assert.Equal(cleaned, RequestRules.CleanText(value));

    [Theory]
    [InlineData("", "Nhập họ tên")]
    [InlineData("A", "ít nhất 2 chữ cái")]
    public void Person_name_messages_separate_empty_from_invalid(string value, string message)
    {
        var validator = new InlineValidator<NameHolder>();
        validator.RuleFor(x => x.Value).PersonName();
        Assert.Contains(message, Assert.Single(validator.Validate(new NameHolder(value)).Errors).ErrorMessage);
    }

    private sealed record Holder(string? Value);
    private sealed record NameHolder(string Value);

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
