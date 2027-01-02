using Authentication.Application;
using Authentication.Infrastructure;
using BuildingBlocks;
using MimeKit;

namespace Pwms.Integration.Tests;

public sealed class IdentityMailTemplateTests
{
    private const string Login = "https://pwms.example.test/login?a=1&b=2";

    [Fact]
    public void Account_mail_shows_the_login_email_and_a_link_to_set_a_password()
    {
        var html = IdentityMailTemplates.AccountCreated("Tiêu đề", "Nguyễn Minh Quân", "quan.nguyen@example.test", Login);

        Assert.Contains(">quan.nguyen@example.test<", html);
        Assert.Contains(">Đặt mật khẩu</a>", html);
        Assert.Contains("72 giờ", html);
        Assert.DoesNotContain("Mật khẩu tạm", html);
        Assert.Contains("href=\"https://pwms.example.test/login?a=1&amp;b=2\"", html);
        AssertComplete(html);
    }

    [Fact]
    public void Otp_mails_show_the_code_and_the_remaining_minutes()
    {
        string[] pages =
        [
            IdentityMailTemplates.VerifyEmail("Tiêu đề", "Quân", "048291", 7),
            IdentityMailTemplates.ResetPassword("Tiêu đề", "Quân", "048291", 7),
            IdentityMailTemplates.LoginCode("Tiêu đề", "Quân", "048291", 7)
        ];

        Assert.All(pages, html =>
        {
            Assert.Contains(">048291<", html);
            Assert.Contains("7 phút", html);
            AssertComplete(html);
        });
        Assert.NotEqual(pages[0], pages[1]);
    }

    [Fact]
    public void Email_change_notice_names_the_owner_and_carries_no_code_or_link()
    {
        var html = IdentityMailTemplates.EmailChanged("Tiêu đề", "Minh");

        Assert.Contains(">Minh<", html);
        Assert.Contains("báo ngay cho người quản lý của bạn hoặc gửi thư tới", html);
        Assert.DoesNotContain("href=", html);
        AssertComplete(html);
    }

    [Fact]
    public void Security_notice_encodes_the_details_and_keeps_their_lines()
    {
        var html = IdentityMailTemplates.Notice(new MailNotice("a@example.test", "Quân", "Tiêu đề", "Mở đầu", "Dòng một\n<script>x</script>", "Lời khuyên"));

        Assert.Contains("<br>&lt;script&gt;x", html);
        Assert.DoesNotContain("<script>", html);
        AssertComplete(html);
    }

    [Fact]
    public void Values_are_encoded_and_never_expanded_as_placeholders()
    {
        var html = IdentityMailTemplates.AccountCreated("Tiêu đề", "<img src=x onerror=alert(1)>", "{{link}}", Login);

        Assert.DoesNotContain("<img src=x", html);
        Assert.Contains("&lt;img src=x", html);
        Assert.Contains(">{{link}}<", html);
    }

    [Fact]
    public void Message_has_plain_text_and_html_without_images()
    {
        var html = IdentityMailTemplates.VerifyEmail("Mã xác thực", "Quân", "048291", 10);
        using var message = IdentityMailSender.Compose(new IdentityMail("staff@example.test", "Mã xác thực", "Mã xác thực: 048291", html),
            "PWMS <pwms@example.test>");

        Assert.Equal("Mã xác thực: 048291", message.TextBody?.Trim());
        Assert.Contains("048291", message.HtmlBody);
        Assert.DoesNotContain("<img", message.HtmlBody);
        Assert.All(message.BodyParts, part => Assert.True(part.ContentType.IsMimeType("text", "*")));
        Assert.Empty(message.Attachments);
    }

    private static void AssertComplete(string html)
    {
        Assert.Contains("Cảng Quốc tế Nam Vân Phong", html);
        // Every mail tells people where to write for help, from the one place the address lives.
        Assert.Contains($">{ProjectContact.SupportEmail}<", html);
        Assert.DoesNotContain("{{", html);
    }
}
