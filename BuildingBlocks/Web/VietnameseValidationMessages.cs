using System.Globalization;
using FluentValidation.Resources;

namespace BuildingBlocks.Web;

internal sealed class VietnameseValidationMessages : LanguageManager
{
    public VietnameseValidationMessages() => Culture = CultureInfo.GetCultureInfo("vi");

    public override string GetString(string key, CultureInfo? culture = null) => key switch
    {
        "EqualValidator" => "Giá trị xác nhận không khớp",
        "NotEmptyValidator" or "NotNullValidator" => "Cần nhập giá trị",
        "LengthValidator" or "MinimumLengthValidator" or "MaximumLengthValidator" => "Độ dài không hợp lệ",
        _ => "Giá trị không hợp lệ",
    };
}
