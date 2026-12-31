namespace Authentication.Application.Features.ResetTwoStep;

public interface IResetTwoStep
{
    Task<UserView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct);

    /// <summary>For the server command, when no other administrator can sign in to do it. False when there is nothing to reset.</summary>
    Task<bool> ExecuteOnServer(string email, string reason, CancellationToken ct);
}
