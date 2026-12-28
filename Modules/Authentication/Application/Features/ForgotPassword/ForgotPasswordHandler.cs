using Pwms.Persistence;

namespace Authentication.Application.Features.ForgotPassword;

internal interface IPasswordResetQueue
{
    Task<bool> Enqueue(string email, string ip, string traceId, CancellationToken ct);
}

internal sealed class ForgotPasswordHandler(IIdentityAccounts accounts, IPasswordResetQueue queue, IUnitOfWork unit)
    : IForgotPassword
{
    public async Task Execute(ForgotPasswordRequest request, OperationContext actor, CancellationToken ct)
    {
        var candidate = request.Email?.Trim();
        if (!RequestRules.IsEmail(candidate)) return;

        var email = accounts.NormalizeEmail(candidate!);
        await unit.ExecuteAsync(token => queue.Enqueue(email, actor.Ip ?? "unknown", actor.TraceId, token), ct);
    }
}
