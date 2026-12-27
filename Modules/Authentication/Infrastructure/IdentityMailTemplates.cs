using System.Net;
using System.Text.RegularExpressions;

namespace Authentication.Infrastructure;

/// <summary>Fills the embedded HTML mail templates. Every value is HTML encoded.</summary>
internal static partial class IdentityMailTemplates
{
    public const string LogoContentId = "pwms-mark";

    private const string Folder = "Authentication.MailTemplates.";
    private static readonly string Layout = ReadText("Layout.html");
    private static readonly string AccountCreatedPage = Page("AccountCreated.html");
    private static readonly string VerifyEmailPage = Page("VerifyEmail.html");
    private static readonly string ResetPasswordPage = Page("ResetPassword.html");
    private static readonly string EmailChangedPage = Page("EmailChanged.html");

    public static byte[] Logo { get; } = ReadBytes("pwms-mark.png");

    public static string AccountCreated(string subject, string fullName, string email, string link) =>
        Fill(AccountCreatedPage, new()
        {
            ["subject"] = subject,
            ["preheader"] = "Đặt mật khẩu của riêng bạn trong 72 giờ.",
            ["fullName"] = fullName,
            ["email"] = email,
            ["link"] = link
        });

    public static string VerifyEmail(string subject, string fullName, string otp, int minutes) =>
        Otp(VerifyEmailPage, subject, "Nhập mã trong thư để xác thực email của bạn.", fullName, otp, minutes);

    public static string ResetPassword(string subject, string fullName, string otp, int minutes) =>
        Otp(ResetPasswordPage, subject, "Nhập mã trong thư để đặt mật khẩu mới.", fullName, otp, minutes);

    public static string EmailChanged(string subject, string fullName) =>
        Fill(EmailChangedPage, new()
        {
            ["subject"] = subject,
            ["preheader"] = "Báo ngay cho người quản lý nếu bạn không yêu cầu thay đổi này.",
            ["fullName"] = fullName
        });

    private static string Otp(string page, string subject, string preheader, string fullName, string otp, int minutes) =>
        Fill(page, new()
        {
            ["subject"] = subject,
            ["preheader"] = preheader,
            ["fullName"] = fullName,
            ["otp"] = otp,
            ["minutes"] = minutes.ToString(System.Globalization.CultureInfo.InvariantCulture)
        });

    // One pass, so a value that looks like a placeholder is never expanded.
    private static string Fill(string page, Dictionary<string, string> values) =>
        Placeholder().Replace(page, match => WebUtility.HtmlEncode(values[match.Groups[1].Value]));

    private static string Page(string name) => Layout.Replace("{{content}}", ReadText(name), StringComparison.Ordinal);

    private static string ReadText(string name)
    {
        using var reader = new StreamReader(Open(name));
        return reader.ReadToEnd();
    }

    private static byte[] ReadBytes(string name)
    {
        using var source = Open(name);
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        return copy.ToArray();
    }

    private static Stream Open(string name) =>
        typeof(IdentityMailTemplates).Assembly.GetManifestResourceStream(Folder + name)
        ?? throw new InvalidOperationException($"Mail template '{name}' is missing.");

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex Placeholder();
}
