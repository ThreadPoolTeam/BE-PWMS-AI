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
    }
}
