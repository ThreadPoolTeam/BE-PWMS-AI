using BuildingBlocks.Web;
using FluentValidation;

namespace Audit.Application;

public record AuditFilter(DateTimeOffset? From = null, DateTimeOffset? To = null, Guid? ActorId = null,
    string? TargetType = null, Guid? TargetId = null, string? Action = null, bool? Succeeded = null);

public sealed record AuditListQuery(DateTimeOffset? From = null, DateTimeOffset? To = null, Guid? ActorId = null,
    string? TargetType = null, Guid? TargetId = null, string? Action = null, bool? Succeeded = null,
    int Page = 1, int PageSize = 25) : AuditFilter(From, To, ActorId, TargetType, TargetId, Action, Succeeded);



public sealed record AuditEventView(Guid Id, DateTimeOffset OccurredAt, Guid? ActorId, string? ActorName,
    string Action, string TargetType, Guid? TargetId, bool Succeeded, string? Ip, string? Reason, string TraceId);

public sealed record AuditEventDetail(AuditEventView Event, System.Text.Json.JsonElement? Before,
    System.Text.Json.JsonElement? After);

public sealed record AuditPage(AuditEventView[] Items, int TotalCount, int Page, int PageSize);

public sealed record AuditSummary(DateOnly Day, int SuccessfulLogins, int UsersLoggedIn, int FailedLogins,
    Dictionary<string, int> CountsByAction);

public static class AuditCodes
{
    public const string Range = "AUDIT_DATE_RANGE";
    public const string ExportLimit = "AUDIT_EXPORT_LIMIT";
}

internal class AuditFilterValidator<T> : AbstractValidator<T> where T : AuditFilter
{
    public AuditFilterValidator()
    {
        RuleFor(q => q.Action).Must(ValidCode).WithMessage("Hành động không hợp lệ");
        RuleFor(q => q.TargetType).Must(ValidCode).WithMessage("Loại đối tượng không hợp lệ");
        RuleFor(q => q.From).Must((q, from) => from is null || q.To is null ||
            (q.To > from && q.To - from <= TimeSpan.FromDays(366))).WithMessage("Khoảng thời gian phải từ 1 đến 366 ngày");
    }

    private static bool ValidCode(string? input) =>
        input is null || input.Trim().Length <= 100 && input.Trim().All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}

internal sealed class AuditListQueryValidator : AuditFilterValidator<AuditListQuery>
{
    public AuditListQueryValidator()
    {
        RuleFor(q => q.Page).PageNumber();
        RuleFor(q => q.PageSize).PageSize();
    }
}

internal sealed class AuditExportQueryValidator : AuditFilterValidator<AuditFilter>;
