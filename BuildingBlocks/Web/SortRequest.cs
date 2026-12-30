using FluentValidation;

namespace BuildingBlocks.Web;

/// <summary>Reads <c>name</c> as ascending and <c>-name</c> as descending.</summary>
public readonly record struct SortRequest(string? Field, bool Descending)
{
    public static SortRequest Parse(string? sort) => string.IsNullOrWhiteSpace(sort) ? default
        : sort.Trim() is ['-', .. var field] ? new(field, true) : new(sort.Trim(), false);
}

public static class SortRules
{
    public static IRuleBuilderOptions<T, string?> SortedBy<T>(this IRuleBuilder<T, string?> rule, params string[] fields) =>
        rule.Must(sort => SortRequest.Parse(sort).Field is not { } field || fields.Contains(field, StringComparer.Ordinal))
            .WithMessage("Cách sắp xếp không hợp lệ");
}
