namespace Authentication.Application.Features.SummarizeUsers;

internal sealed class SummarizeUsersHandler(IUserDirectory directory) : ISummarizeUsers
{
    public Task<UserSummary> Execute(UserSummaryFilter filter, CancellationToken ct) => directory.Summarize(filter, ct);
}
