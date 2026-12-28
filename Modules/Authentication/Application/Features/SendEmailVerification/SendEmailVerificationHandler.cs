using BuildingBlocks.Exceptions;
using Pwms.Persistence;

namespace Authentication.Application.Features.SendEmailVerification;

internal sealed class SendEmailVerificationHandler(IIdentityAccounts accounts,
    IIdentityOtp codes, IUnitOfWork unit, TimeProvider clock) : ISendEmailVerification
{
    public async Task Execute(OperationContext actor, CancellationToken ct)
    {
        var retryAfter = await unit.ExecuteAsync(async token =>
        {
            var user = await accounts.RequireActor(actor, clock.GetUtcNow(), token);
            return user.EmailConfirmed ? null : await codes.QueueVerification(user.Id, actor, token);
        }, ct);
        if (retryAfter is { } seconds)
            throw new AppException(429, ApiCodes.TooManyRequests, "Vui lòng chờ trước khi gửi lại mã")
            {
                RetryAfterSeconds = seconds
            };
    }
}
