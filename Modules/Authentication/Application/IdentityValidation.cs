using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application;

internal sealed class SecurityPolicyValidator : AbstractValidator<SecurityPolicy>
{
    public SecurityPolicyValidator()
    {
        RuleFor(r => r.PasswordMinLength).InclusiveBetween(10, 128).WithMessage("Độ dài tối thiểu phải từ 10 đến 128");
        RuleFor(r => r.PasswordHistoryCount).InclusiveBetween(3, 12).WithMessage("Số mật khẩu cần kiểm tra phải từ 3 đến 12");
        RuleFor(r => r.FailedLoginLimit).InclusiveBetween(1, 5).WithMessage("Số lần sai phải từ 1 đến 5");
        RuleFor(r => r.FailedLoginWindowMinutes).InclusiveBetween(15, 60).WithMessage("Cửa sổ đếm phải từ 15 đến 60 phút");
        RuleFor(r => r.LockoutMinutes).InclusiveBetween(15, 60).WithMessage("Thời gian khóa phải từ 15 đến 60 phút");
        RuleFor(r => r.SessionIdleMinutes).InclusiveBetween(1, 30).WithMessage("Hạn nhàn rỗi phải từ 1 đến 30 phút");
        RuleFor(r => r.SessionMaxHours).InclusiveBetween(1, 12).WithMessage("Hạn phiên phải từ 1 đến 12 giờ");
        RuleFor(r => r.IpFailedLoginLimit).InclusiveBetween(30, 500).WithMessage("Số lần sai mỗi IP phải từ 30 đến 500");
        RuleFor(r => r.IpFailedLoginLimitWithoutTurnstile).InclusiveBetween(10, 100)
            .WithMessage("Số lần sai mỗi IP khi bỏ qua Turnstile phải từ 10 đến 100");
        RuleFor(r => r.IpFailedLoginLimitWithoutTurnstile).LessThanOrEqualTo(r => r.IpFailedLoginLimit)
            .WithMessage("Số lần sai khi bỏ qua Turnstile không được lớn hơn mức bình thường");
        RuleFor(r => r.IpBlockMinutes).InclusiveBetween(5, 60).WithMessage("Thời gian chặn IP phải từ 5 đến 60 phút");
        RuleFor(r => r.LockedAccountsAlertCount).InclusiveBetween(3, 50).WithMessage("Số tài khoản bị khóa phải từ 3 đến 50");
        RuleFor(r => r.LockedAccountsAlertWindowMinutes).InclusiveBetween(5, 60)
            .WithMessage("Thời gian đếm tài khoản bị khóa phải từ 5 đến 60 phút");
        RuleFor(r => r.ResetCodesAlertCount).InclusiveBetween(5, 50).WithMessage("Số mã đặt lại trong ngày phải từ 5 đến 50");
        RuleFor(r => r.AlertGroupingMinutes).InclusiveBetween(15, 240).WithMessage("Thời gian gộp cảnh báo phải từ 15 đến 240 phút");
    }
}
