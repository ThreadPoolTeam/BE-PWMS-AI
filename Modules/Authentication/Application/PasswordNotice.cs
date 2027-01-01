using Authentication.Domain;
using BuildingBlocks;

namespace Authentication.Application;

internal sealed class PasswordNotice(ISecurityNotices notices)
{
    public Task Send(User user, string change, OperationContext actor, DateTimeOffset now, CancellationToken ct) =>
        notices.Send([new MailNotice(user.Email!, user.FullName, $"Mật khẩu 2TY của bạn đã được {change}",
            $"Mật khẩu tài khoản 2TY của bạn vừa được {change}.", NoticeText.Source(actor, now),
            $"Không phải bạn? Hãy đặt lại mật khẩu ngay bằng chức năng quên mật khẩu trên màn đăng nhập và báo cho quản trị viên, hoặc gửi thư đến {ProjectContact.SupportEmail}.")], ct);
}
