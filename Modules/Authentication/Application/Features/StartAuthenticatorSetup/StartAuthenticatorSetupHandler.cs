using Authentication.Domain;

namespace Authentication.Application.Features.StartAuthenticatorSetup;

internal sealed class StartAuthenticatorSetupHandler(LoginSteps steps, ITwoStepStore store, IIdentityAccounts accounts)
    : IStartAuthenticatorSetup
{
    public Task<AuthenticatorSetup> Execute(StartAuthenticatorSetupRequest request, string? challenge, OperationContext actor,
        CancellationToken ct) =>
        steps.Answer<AuthenticatorSetup>(challenge, [LoginChallenge.AppSetup], actor, async (step, token) =>
        {
            if (!store.AcceptsEmailCode(step.Challenge, request.Code, step.Now)) return null;

            // The code stays valid for this login, so reloading the page shows the same QR code again.
            step.Challenge.EmailVerifiedAt ??= step.Now;
            if (!step.User.EmailConfirmed)
            {
                step.User.EmailConfirmed = true;
                step.User.Touch(step.Now);
            }
            var secret = store.PrepareSecret(step.Challenge);
            await accounts.Save(token);
            return new AuthenticatorSetup(Totp.SetupUri(secret, step.User.Email!), secret);
        }, ct);
}
