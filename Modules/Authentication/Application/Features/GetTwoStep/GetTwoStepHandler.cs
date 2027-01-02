using Authentication.Domain;

namespace Authentication.Application.Features.GetTwoStep;

internal sealed class GetTwoStepHandler(LoginSteps steps, ITwoStepStore store, TimeProvider clock) : IGetTwoStep
{
    public async Task<TwoStepView> Execute(string[] deviceTokens, OperationContext actor, CancellationToken ct)
    {
        var id = actor.UserId!.Value;
        // Only people with a confirmed email reach this endpoint.
        var method = await steps.MethodFor(id, emailConfirmed: true, ct);
        return new TwoStepView(method,
            method == LoginChallenge.App ? await store.CountRecoveryCodes(id, ct) : null,
            method == LoginChallenge.Email ? await store.ListDevices(id, deviceTokens, clock.GetUtcNow(), ct) : []);
    }
}
