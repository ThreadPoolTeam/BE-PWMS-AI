using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Authentication.Infrastructure;

internal interface IIdentityMailSender
{
    bool IsConfigured { get; }
    string LoginUrl { get; }
    Task Send(IdentityMail message, CancellationToken ct);
}

internal sealed record IdentityMail(string Email, string Subject, string Body, string Html, Guid? UserId = null);

internal sealed class SmtpSettings
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? From { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? LoginUrl { get; set; }
    public bool AllowPlaintext { get; set; }
}

internal sealed class IdentityMailSender(IOptions<SmtpSettings> settings, IHostEnvironment environment) : IIdentityMailSender
{
    private readonly SmtpSettings _settings = settings.Value;

    public string LoginUrl => _settings.LoginUrl!;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_settings.Host) && _settings.Port is > 0 and <= 65535 &&
        MailboxAddress.TryParse(_settings.From, out _) &&
        (string.IsNullOrWhiteSpace(_settings.Username) || !string.IsNullOrWhiteSpace(_settings.Password)) &&
        (!_settings.AllowPlaintext || (environment.IsDevelopment() && string.IsNullOrWhiteSpace(_settings.Username))) &&
        Uri.TryCreate(LoginUrl, UriKind.Absolute, out var url) && string.IsNullOrEmpty(url.UserInfo) &&
        (url.Scheme == Uri.UriSchemeHttps ||
         (environment.IsDevelopment() && url.IsLoopback && url.Scheme == Uri.UriSchemeHttp));

    public async Task Send(IdentityMail mail, CancellationToken ct)
    {
        using var message = Compose(mail, _settings.From!);
        using var client = new SmtpClient { Timeout = 15_000 };
        var security = _settings.AllowPlaintext ? SecureSocketOptions.None
            : _settings.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(_settings.Host!, _settings.Port, security, ct);
        if (!string.IsNullOrWhiteSpace(_settings.Username))
            await client.AuthenticateAsync(_settings.Username, _settings.Password!, ct);
        await client.SendAsync(new SmtpSendRequest(message), ct);
        await client.DisconnectAsync(true, ct);
    }

    internal static MimeMessage Compose(IdentityMail mail, string from)
    {
        var body = new BodyBuilder { TextBody = mail.Body, HtmlBody = mail.Html };
        var logo = body.LinkedResources.Add("pwms-mark.png", IdentityMailTemplates.Logo, new ContentType("image", "png"));
        logo.ContentId = IdentityMailTemplates.LogoContentId;

        var message = new MimeMessage { Subject = mail.Subject, Body = body.ToMessageBody() };
        message.From.Add(MailboxAddress.Parse(from));
        message.To.Add(new MailboxAddress(string.Empty, mail.Email));
        return message;
    }
}
