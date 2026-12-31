using Authentication.Domain;

namespace Authentication.Application.Features.VerifyLogin;

internal sealed class VerifyLoginHandler(LoginSteps steps, ITwoStepStore store) : IVerifyLogin
{
    public Task<VerifiedLogin> Execute(VerifyLoginRequest request, string? challenge, OperationContext actor, CancellationToken ct) =>
        steps.Answer<VerifiedLogin>(challenge, [LoginChallenge.Email, LoginChallenge.App], actor, async (step, token) =>
        {
            var byEmail = step.Challenge.Method == LoginChallenge.Email;
            var accepted = byEmail ? store.AcceptsEmailCode(step.Challenge, request.Code, step.Now)
                : await store.AcceptsApp(step.User.Id, request.Code, step.Now, token);
            if (!accepted) return null;

            step.Challenge.Finish(step.Now);
            var device = byEmail && request.RememberDevice ? store.Trust(step.User.Id, step.Subject.UserAgent, step.Now) : null;
            return new VerifiedLogin(await steps.SignIn(step.User, step.Policy, step.Subject, step.Now, token), device);
        }, ct);
}
