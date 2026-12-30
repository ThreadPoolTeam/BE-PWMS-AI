using BuildingBlocks.Web;
using FluentValidation;

namespace Audit.Application;

/// <summary>Several values of one condition mean any of them. Actions and target types together are one condition.</summary>
public record AuditFilter(DateTimeOffset? From = null, DateTimeOffset? To = null, Guid[]? ActorId = null,
    string[]? TargetType = null, Guid? TargetId = null, string[]? Action = null, bool? Succeeded = null);

public sealed record AuditListQuery(DateTimeOffset? From = null, DateTimeOffset? To = null, Guid[]? ActorId = null,
    string[]? TargetType = null, Guid? TargetId = null, string[]? Action = null, bool? Succeeded = null,
    string? Sort = null, int Page = 1, int PageSize = 25) : AuditFilter(From, To, ActorId, TargetType, TargetId, Action, Succeeded);



public sealed record AuditEventView(Guid Id, DateTimeOffset OccurredAt, Guid? ActorId, string? ActorName,
    string Action, string TargetType, Guid? TargetId, bool Succeeded, string? Ip, string? Reason, string TraceId);

public sealed record AuditEventDetail(AuditEventView Event, System.Text.Json.JsonElement? Before,
    System.Text.Json.JsonElement? After);

public sealed record AuditPage(AuditEventView[] Items, int TotalCount, int Page, int PageSize);

public sealed record AuditSummary(DateOnly Day, int SuccessfulLogins, int UsersLoggedIn, int FailedLogins,
    Dictionary<string, int> CountsByAction);

public sealed record AuditDay(DateOnly Day, int Total, int Failed, int SuccessfulLogins, int FailedLogins);

public static class AuditCodes
{
    public const string Range = "AUDIT_DATE_RANGE";
    public const string ExportLimit = "AUDIT_EXPORT_LIMIT";
}

internal class AuditFilterValidator<T> : AbstractValidator<T> where T : AuditFilter
{
    public AuditFilterValidator()
    {
        RuleFor(q => q.ActorId).Choices();
        RuleFor(q => q.Action).Must(ValidCodes).WithMessage("Hành động không hợp lệ");
        RuleFor(q => q.TargetType).Must(ValidCodes).WithMessage("Loại đối tượng không hợp lệ");
    }

    private static bool ValidCodes(string[]? inputs) =>
        inputs is null || inputs.Length <= RequestRules.MaxChoices && inputs.All(ValidCode);

    private static bool ValidCode(string? input) =>
        input is null || input.Trim().Length <= 100 && input.Trim().All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}

internal sealed class AuditListQueryValidator : AuditFilterValidator<AuditListQuery>
{
    public AuditListQueryValidator()
    {
        RuleFor(q => q.Sort).SortedBy("occurredAt");
        RuleFor(q => q.Page).PageNumber();
        RuleFor(q => q.PageSize).PageSize();
    }
}

internal sealed class AuditExportQueryValidator : AuditFilterValidator<AuditFilter>;
