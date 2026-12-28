namespace Authentication.Application.Features.ImportUsers;

internal sealed class ImportRowsException(IEnumerable<ImportIssue> issues) : BuildingBlocks.Exceptions.AppException(
    422, IdentityCodes.ImportRowsInvalid, "Tệp có dòng không hợp lệ",
    issues.GroupBy(x => $"rows[{x.Row}].{x.Column}")
        .ToDictionary(g => g.Key, g => g.Select(i => i.Message).Distinct().ToArray()))
{
    public override IReadOnlyDictionary<string, object?> Details => new Dictionary<string, object?> { ["rowErrors"] = Rows };
    public ImportIssue[] Rows { get; } = issues.OrderBy(i => i.Row).ThenBy(i => i.Column).ToArray();
}
