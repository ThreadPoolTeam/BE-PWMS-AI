using Authentication.Domain;

namespace Authentication.Application.Features.ConfirmAuthenticatorSetup;

internal sealed class ConfirmAuthenticatorSetupHandler(LoginSteps steps, ITwoStepStore store, IIdentityAudit audit)
    : IConfirmAuthenticatorSetup
{
    public Task<LinkedAuthenticator> Execute(ConfirmAuthenticatorSetupRequest request, string? challenge, OperationContext actor,
        CancellationToken ct) =>
        steps.Answer<LinkedAuthenticator>(challenge, [LoginChallenge.AppSetup], actor, async (step, token) =>
        {
            if (step.Challenge is not { EmailVerifiedAt: not null, ProtectedSecret: not null }) throw Errors.InvalidLoginStep();
            if (await store.LinkApp(step.Challenge, request.Code, step.Now, token) is not { } recoveryCodes) return null;

            step.Challenge.Finish(step.Now);
            var grant = await steps.SignIn(step.User, step.Policy, step.Subject, step.Now, token);
            await audit.Write(step.Subject, "TWO_STEP_ENABLED", "USER", step.User.Id, token);
            return new LinkedAuthenticator(grant, recoveryCodes);
        }, ct);
}
