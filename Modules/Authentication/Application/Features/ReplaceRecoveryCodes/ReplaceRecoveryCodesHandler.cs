using Authentication.Domain;
using BuildingBlocks;
using BuildingBlocks.Exceptions;
using Pwms.Persistence;

namespace Authentication.Application.Features.ReplaceRecoveryCodes;

internal sealed class ReplaceRecoveryCodesHandler(IIdentityAccounts accounts, LoginSteps steps, ITwoStepStore store,
    ISecurityNotices notices, IIdentityAudit audit, IUnitOfWork unit, TimeProvider clock) : IReplaceRecoveryCodes
{
    private const string Action = "RECOVERY_CODES_REPLACED";

    public async Task<RecoveryCodesResponse> Execute(ReplaceRecoveryCodesRequest request, OperationContext actor, CancellationToken ct)
    {
        // A wrong code is saved before the error is thrown, because an exception would undo the count.
        var (codes, error) = await unit.ExecuteAsync<(string[]?, AppException?)>(async token =>
        {
            var now = clock.GetUtcNow();
            var user = await accounts.RequireActor(actor, now, token);
            if (await steps.MethodFor(user.Id, user.EmailConfirmed, token) != LoginChallenge.App ||
                await store.FindApp(user.Id, token) is not { } app)
                throw new AppException(409, ApiCodes.Conflict, "Tài khoản chưa cài ứng dụng xác thực");

            if (app.BlockedUntil(now) is { } blocked) return (null, Errors.TooManyWrongCodes(blocked - now));
            if (!await store.AcceptsApp(user.Id, request.Code, now, token))
            {
                app.RecordFailedCheck(now);
                await accounts.Save(token);
                await audit.Write(actor, Action, "USER", user.Id, token, succeeded: false, reason: IdentityCodes.OtpInvalid);
                return (null, app.BlockedUntil(now) is { } until ? Errors.TooManyWrongCodes(until - now) : Errors.InvalidOtp());
            }

            app.FailedCheckTimes = [];
            var fresh = await store.ReplaceRecoveryCodes(user.Id, token);
            await audit.Write(actor, Action, "USER", user.Id, token);
            await notices.Send([new MailNotice(user.Email!, user.FullName, "Mã dự phòng 2TY của bạn đã được tạo lại",
                "Bộ mã dự phòng để đăng nhập tài khoản 2TY của bạn vừa được tạo lại. Các mã cũ không còn dùng được.",
                NoticeText.Source(actor, now),
                $"Không phải bạn? Hãy đổi mật khẩu ngay và báo cho quản trị viên khác, hoặc gửi thư đến {ProjectContact.SupportEmail}.")], token);
            return (fresh, null);
        }, ct);
        return new RecoveryCodesResponse(codes ?? throw error!);
    }
}
