using FluentValidation;

namespace BuildingBlocks.Web;

public static class RequestRules
{
    public static IRuleBuilderOptions<T, string?> Text<T>(this IRuleBuilder<T, string?> rule, int max, bool required = true) =>
        rule.Must(value => string.IsNullOrWhiteSpace(value) ? !required
            : value.Trim().Length <= max && !value.Any(char.IsControl))
            .WithMessage("Nội dung không hợp lệ hoặc vượt quá độ dài cho phép");

    public static IRuleBuilderOptions<T, string> Identifier<T>(this IRuleBuilder<T, string> rule, int max) =>
        rule.Must(value => value is not null && value.Trim().Length > 0 && value.Trim().Length <= max &&
            value.Trim().All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            .WithMessage("Mã chỉ được chứa chữ cái không dấu, số, dấu chấm, gạch ngang và gạch dưới");

    public static bool IsEmail(string? value) => value is not null && value.Trim().Length <= 254 &&
        System.Net.Mail.MailAddress.TryCreate(value.Trim(), out var address) && address.Address == value.Trim() &&
        !value.Any(char.IsControl);

    public static IRuleBuilderOptions<T, string> Email<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(IsEmail).WithMessage("Địa chỉ email không hợp lệ");
    public static IRuleBuilderOptions<T, string?> Phone<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(value => string.IsNullOrWhiteSpace(value) || (value.Trim().Length <= 32 &&
            value.Trim().Any(char.IsAsciiDigit) && value.Trim().All(c => char.IsAsciiDigit(c) || c is '+' or '-' or '(' or ')' or ' ')))
            .WithMessage("Số điện thoại không hợp lệ");

    public static IRuleBuilderOptions<T, int> Version<T>(this IRuleBuilder<T, int> rule) =>
        rule.GreaterThan(0).WithMessage("Phiên bản không hợp lệ");

    public static IRuleBuilderOptions<T, Guid[]> Ids<T>(this IRuleBuilder<T, Guid[]> rule, bool required) =>
        rule.Must(ids => ids is not null && (!required || ids.Length > 0) && ids.Length <= 100 &&
            !ids.Contains(Guid.Empty) && ids.Distinct().Count() == ids.Length)
            .WithMessage("Danh sách lựa chọn không hợp lệ");

    public static IRuleBuilderOptions<T, string> Password<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(value => value is { Length: > 0 and <= 128 })
            .WithMessage("Mật khẩu không hợp lệ");

    public static IRuleBuilderOptions<T, int> PageNumber<T>(this IRuleBuilder<T, int> rule) =>
        rule.InclusiveBetween(1, PagingRequest.MaxPage).WithMessage("Số trang không hợp lệ");

    public static IRuleBuilderOptions<T, int> PageSize<T>(this IRuleBuilder<T, int> rule) =>
        rule.InclusiveBetween(1, PagingRequest.MaxPageSize).WithMessage("Kích thước trang không hợp lệ");
    public static bool IsOpaqueToken(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static bool IsOtp(string? code) => code is { Length: 6 } && code.All(char.IsAsciiDigit);

    public static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
