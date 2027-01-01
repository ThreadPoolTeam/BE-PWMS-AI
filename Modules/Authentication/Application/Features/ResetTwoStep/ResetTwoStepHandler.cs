using Authentication.Domain;
using BuildingBlocks.Exceptions;
using Pwms.Persistence;

namespace Authentication.Application.Features.ResetTwoStep;

internal sealed class ResetTwoStepHandler(UserAccountChanges changes, ITwoStepStore store, IIdentitySessions sessions,
    IIdentityAccounts accounts, ISecurityAlerts alerts, IIdentityAudit audit, IUnitOfWork unit, TimeProvider clock) : IResetTwoStep
{
    private const string Action = "USER_TWO_STEP_RESET";

    public Task<UserView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, Action, request.Reason, async (user, _, now, token) =>
        {
            if (id == actor.UserId)
                throw new AppException(409, ApiCodes.Conflict, "Bạn không thể tự đặt lại xác thực 2 bước. Vui lòng nhờ quản trị viên khác");
            if (!await Reset(user, request.Reason, actor, now, token))
                throw new AppException(409, ApiCodes.Conflict, "Tài khoản chưa cài ứng dụng xác thực");
            return null;
        }, ct);

    public Task<bool> ExecuteOnServer(string email, string reason, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var user = await accounts.LockUserByEmail(accounts.NormalizeEmail(email), token);
            var actor = new OperationContext(null, null, null, null, null, Guid.CreateVersion7().ToString("N"));
            var now = clock.GetUtcNow();
            if (user is null || !await Reset(user, reason, actor, now, token)) return false;
            user.Touch(now);
            await accounts.Save(token);
            await audit.Write(actor, Action, "USER", user.Id, token, reason: reason.Trim());
            return true;
        }, ct);

    private async Task<bool> Reset(User user, string reason, OperationContext actor, DateTimeOffset now, CancellationToken ct)
    {
        if (!await store.RemoveApp(user.Id, ct)) return false;
        await store.Forget(user.Id, now, ct);
        await sessions.Revoke(user.Id, now, "TWO_STEP_RESET", ct);
        await alerts.Raise(SecurityAlert.TwoStepReset,
            $"Xác thực 2 bước của {NoticeText.Account(user)} đã được đặt lại.\nLý do: {reason.Trim()}\n" +
            $"Người thực hiện: {actor.Name ?? "Lệnh trên máy chủ"}, địa chỉ IP {actor.Ip ?? "không rõ"}.", await accounts.Policy(ct), ct);
        return true;
    }
}
