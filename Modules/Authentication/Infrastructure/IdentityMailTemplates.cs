using System.Net;
using System.Text.RegularExpressions;
using Authentication.Application;
using BuildingBlocks;

namespace Authentication.Infrastructure;

/// <summary>Fills the embedded HTML mail templates. Every value is HTML encoded.</summary>
internal static partial class IdentityMailTemplates
{
    private const string Folder = "Authentication.MailTemplates.";
    private static readonly string Layout = ReadText("Layout.html");
    private static readonly string AccountCreatedPage = Page("AccountCreated.html");
    private static readonly string VerifyEmailPage = Page("VerifyEmail.html");
    private static readonly string ResetPasswordPage = Page("ResetPassword.html");
    private static readonly string LoginCodePage = Page("LoginCode.html");
    private static readonly string NoticePage = Page("Notice.html");
    private static readonly string EmailChangedPage = Page("EmailChanged.html");

    public static string AccountCreated(string subject, string fullName, string email, string link) =>
        Fill(AccountCreatedPage, new()
        {
            ["subject"] = subject,
            ["preheader"] = "Đặt mật khẩu trong vòng 72 giờ để kích hoạt tài khoản",
            ["fullName"] = fullName,
            ["email"] = email,
            ["link"] = link
        });

    public static string VerifyEmail(string subject, string fullName, string otp, int minutes) =>
        Otp(VerifyEmailPage, subject, "Dùng mã trong thư để xác nhận địa chỉ email của bạn", fullName, otp, minutes);

    public static string ResetPassword(string subject, string fullName, string otp, int minutes) =>
        Otp(ResetPasswordPage, subject, "Dùng mã trong thư để tiếp tục đặt lại mật khẩu", fullName, otp, minutes);

    public static string LoginCode(string subject, string fullName, string otp, int minutes) =>
        Otp(LoginCodePage, subject, "Dùng mã trong thư để hoàn tất đăng nhập", fullName, otp, minutes);

    public static string Notice(MailNotice notice) => Fill(NoticePage, new()
    {
        ["subject"] = notice.Subject,
        ["preheader"] = notice.Intro,
        ["fullName"] = notice.FullName,
        ["intro"] = notice.Intro,
        ["details"] = notice.Details,
        ["advice"] = notice.Advice
    });

    public static string EmailChanged(string subject, string fullName) =>
        Fill(EmailChangedPage, new()
        {
            ["subject"] = subject,
            ["preheader"] = "Vui lòng báo ngay cho người quản lý nếu bạn không yêu cầu thay đổi này",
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
    private static string Fill(string page, Dictionary<string, string> values)
    {
        values["supportEmail"] = ProjectContact.SupportEmail;
        return Placeholder().Replace(page, match => WebUtility.HtmlEncode(values[match.Groups[1].Value])
            .Replace("\n", "<br>", StringComparison.Ordinal));
    }

    private static string Page(string name) => Layout.Replace("{{content}}", ReadText(name), StringComparison.Ordinal);

    private static string ReadText(string name)
    {
        using var source = typeof(IdentityMailTemplates).Assembly.GetManifestResourceStream(Folder + name)
            ?? throw new InvalidOperationException($"Mail template '{name}' is missing.");
        using var reader = new StreamReader(source);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex Placeholder();
}
