using FluentValidation;
using Microsoft.AspNetCore.Http;

namespace BuildingBlocks.Web;

public sealed record MultipartFileRequest(IFormFile? File)
{
    public const int MaxFileBytes = 2 * 1024 * 1024;
    public const int MaxRequestBytes = MaxFileBytes + 16 * 1024;
}

internal sealed class MultipartFileRequestValidator : AbstractValidator<MultipartFileRequest>
{
    public MultipartFileRequestValidator() =>
        RuleFor(r => r.File).Must(file => file is { Length: > 0 }).WithMessage("Cần chọn tệp có dữ liệu");
}
