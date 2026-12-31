using Authentication.Domain;

namespace Authentication.Application;

internal sealed record AdministratorAccess(Guid UserId, string FullName, string Email, string[] Permissions);

/// <summary>Compares who holds administrative permissions before and after a change, and reports every difference by mail.</summary>
internal sealed class AdministratorChanges(IIdentityAccounts accounts, IIdentitySessions sessions, ISecurityAlerts alerts,
    ISecurityNotices notices, SignInProtection protection, TimeProvider clock)
{
    public Task<AdministratorAccess[]> Snapshot(CancellationToken ct) => accounts.Administrators(ct);

    public async Task Report(AdministratorAccess[] before, OperationContext actor, CancellationToken ct)
    {
        var after = await accounts.Administrators(ct);
        var now = clock.GetUtcNow();
        var lines = new List<string>();
        var lost = new List<MailNotice>();
        foreach (var id in before.Concat(after).Select(a => a.UserId).Distinct())
        {
            var old = before.SingleOrDefault(a => a.UserId == id);
            var current = after.SingleOrDefault(a => a.UserId == id);
            var granted = (current?.Permissions ?? []).Except(old?.Permissions ?? []).ToArray();
            var removed = (old?.Permissions ?? []).Except(current?.Permissions ?? []).ToArray();
            var person = current ?? old!;
            if (granted.Length > 0) lines.Add($"{person.FullName} ({person.Email}) được cấp quyền: {Names(granted)}.");
            if (removed.Length > 0)
            {
                lines.Add($"{person.FullName} ({person.Email}) không còn quyền: {Names(removed)}.");
                lost.Add(new MailNotice(person.Email, person.FullName, "Quyền quản trị 2TY của bạn đã thay đổi",
                    $"Tài khoản của bạn không còn các quyền quản trị sau: {Names(removed)}.",
                    $"Thời gian: {NoticeText.Time(now)}\nNgười thực hiện: {actor.Name ?? "Lệnh trên máy chủ"}",
                    "Nếu bạn không biết về thay đổi này, vui lòng báo ngay cho quản trị viên khác."));
            }

            // Sessions opened before the promotion did not use the authenticator app.
            if (protection.TwoStep && old is null) await sessions.Revoke(id, now, "ADMIN_ACCESS_GRANTED", ct);
        }
        if (lines.Count == 0) return;

        lines.Add($"Người thực hiện: {actor.Name ?? "Lệnh trên máy chủ"}, địa chỉ IP {actor.Ip ?? "không rõ"}.");
        await alerts.Raise(SecurityAlert.PermissionsChanged, string.Join('\n', lines), await accounts.Policy(ct), ct);
        await notices.Send(lost, ct);
    }

    private static string Names(IEnumerable<string> permissions) => string.Join(", ", permissions.Select(NoticeText.Permission));
}
