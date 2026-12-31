using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class SecurityAlerts(IdentityDbContext db, ISecurityNotices notices, IUnitOfWork unit, TimeProvider clock) : ISecurityAlerts
{
    private const int MaxLinesPerMail = 50;

    public async Task Raise(string type, string detail, SecurityPolicy policy, CancellationToken ct)
    {
        await LockType(type, ct);
        db.SecurityAlerts.Add(new SecurityAlert { Type = type, Detail = detail, OccurredAt = clock.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        await SendIfDue(type, policy, ct);
    }

    /// <summary>Sends the summaries whose waiting time is over.</summary>
    public async Task SendSummaries(SecurityPolicy policy, CancellationToken ct)
    {
        var waiting = await db.SecurityAlerts.Where(a => a.SentAt == null).Select(a => a.Type).Distinct().ToArrayAsync(ct);
        foreach (var type in waiting)
            await unit.ExecuteAsync(async token =>
            {
                await LockType(type, token);
                await SendIfDue(type, policy, token);
                return true;
            }, ct);
    }

    private Task LockType(string type, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT pg_advisory_xact_lock(hashtextextended({type}, 71049004))", ct);

    private async Task SendIfDue(string type, SecurityPolicy policy, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var since = now.AddMinutes(-policy.AlertGroupingMinutes);
        if (SecurityAlert.IsGrouped(type) && await db.SecurityAlerts.AnyAsync(a => a.Type == type && a.SentAt > since, ct)) return;

        var waiting = await db.SecurityAlerts.Where(a => a.Type == type && a.SentAt == null)
            .OrderBy(a => a.OccurredAt).ToListAsync(ct);
        if (waiting.Count == 0) return;
        foreach (var alert in waiting) alert.SentAt = now;
        await db.SaveChangesAsync(ct);

        var lines = waiting.TakeLast(MaxLinesPerMail).Select(a => $"{NoticeText.Time(a.OccurredAt)}: {a.Detail}");
        var details = string.Join("\n\n", waiting.Count > MaxLinesPerMail
            ? lines.Prepend($"Có {waiting.Count} sự kiện, dưới đây là {MaxLinesPerMail} sự kiện gần nhất.") : lines);
        var (subject, advice) = Describe(type);
        var recipients = await Recipients(ct);
        await notices.Send([.. recipients.Select(r => new MailNotice(r.Email, r.FullName, "Cảnh báo 2TY: " + subject,
            $"Hệ thống ghi nhận: {subject}.", details, advice))], ct);
    }

    private async Task<(string Email, string FullName)[]> Recipients(CancellationToken ct)
    {
        var administrators = await (from user in db.Users
                                    where user.IsActive && user.EmailConfirmed && user.ActivatedAt != null &&
                                        db.UserRoles.Any(m => m.UserId == user.Id &&
                                            db.Roles.Any(r => r.Id == m.RoleId && r.IsActive && r.Code == Access.SystemAdmin))
                                    select new { user.Email, user.FullName }).ToArrayAsync(ct);
        return administrators.Select(a => (a.Email!, a.FullName))
            .Append((ProjectContact.SupportEmail, "Đội ngũ 2TY")).DistinctBy(r => r.Item1.ToUpperInvariant()).ToArray();
    }

    private static (string Subject, string Advice) Describe(string type) => type switch
    {
        SecurityAlert.AccountsLocked => ("nhiều tài khoản bị khóa", "Vui lòng xem nhật ký đăng nhập để biết có phải ai đó đang dò mật khẩu hay không."),
        SecurityAlert.AddressBlocked => ("địa chỉ IP bị chặn", "Nếu đây là mạng của công ty, hãy hỏi xem ai đang đăng nhập sai. Nếu không, bạn không cần làm gì thêm."),
        SecurityAlert.ResetCodes => ("nhiều mã đặt lại mật khẩu", "Vui lòng hỏi chủ tài khoản xem có phải họ yêu cầu hay không."),
        SecurityAlert.PermissionsChanged => ("quyền quản trị thay đổi", "Nếu bạn không biết về thay đổi này, hãy kiểm tra nhật ký và thu hồi quyền ngay."),
        SecurityAlert.SettingsChanged => ("cấu hình bảo mật thay đổi", "Nếu bạn không biết về thay đổi này, hãy khôi phục cấu hình cũ và kiểm tra nhật ký."),
        SecurityAlert.TwoStepReset => ("đặt lại xác thực 2 bước", "Nếu bạn không biết về thay đổi này, hãy ngưng tài khoản đó và kiểm tra nhật ký."),
        SecurityAlert.Turnstile => ("trạng thái Cloudflare Turnstile", "Nếu tình trạng kéo dài, hãy kiểm tra trang trạng thái của Cloudflare và cấu hình của máy chủ."),
        _ => ("hoạt động bất thường", "Vui lòng kiểm tra nhật ký.")
    };
}
