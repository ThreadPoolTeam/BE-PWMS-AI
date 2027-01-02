using Authentication.Domain;

namespace Authentication.Application.Features.ResendLoginCode;

internal sealed class ResendLoginCodeHandler(LoginSteps steps, ITwoStepStore store, IIdentityAccounts accounts) : IResendLoginCode
{
    public Task Execute(string? challenge, OperationContext actor, CancellationToken ct) =>
        steps.Answer<object>(challenge, [LoginChallenge.Email, LoginChallenge.AppSetup], actor, async (step, token) =>
        {
            // The address is already proven, so another code would do nothing.
            if (step.Challenge.EmailVerifiedAt is not null) throw Errors.InvalidLoginStep();
            if (await store.SendCode(step.Challenge, step.Subject, step.Now, token) is { } seconds) throw Errors.CodeCooldown(seconds);
            await accounts.Save(token);
            return true;
        }, ct);
}
