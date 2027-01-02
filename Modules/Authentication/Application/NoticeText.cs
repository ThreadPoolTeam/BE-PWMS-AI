using Authentication.Domain;

namespace Authentication.Application;

/// <summary>Wording shared by the mails about account safety.</summary>
internal static class NoticeText
{
    public static string Time(DateTimeOffset value) => value.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm 'ngày' dd/MM/yyyy",
        System.Globalization.CultureInfo.InvariantCulture);

    public static string Source(OperationContext actor, DateTimeOffset now) =>
        $"Thời gian: {Time(now)}\nThiết bị: {Device(actor.UserAgent)}\nĐịa chỉ IP: {actor.Ip ?? "không rõ"}";

    public static string Account(User user) => $"{user.FullName} ({user.Email})";

    public static string Device(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return "không rõ";
        // Order matters: Edge and Opera also call themselves Chrome, and Chrome calls itself Safari.
        var browser = First(userAgent, ("Edg", "Edge"), ("OPR/", "Opera"), ("Firefox/", "Firefox"), ("Chrome/", "Chrome"),
            ("CriOS/", "Chrome"), ("Safari/", "Safari"));
        var system = First(userAgent, ("Android", "Android"), ("iPhone", "iPhone"), ("iPad", "iPad"), ("Windows", "Windows"),
            ("Mac OS", "macOS"), ("Linux", "Linux"));
        return (browser, system) switch
        {
            (null, null) => "không rõ",
            (null, _) => system,
            (_, null) => browser,
            _ => $"{browser} trên {system}"
        };
    }

    public static string Permission(string code) => code switch
    {
        Access.UserManage => "Quản lý tài khoản",
        Access.RoleManage => "Quản lý vai trò và quyền",
        Access.ConfigManage => "Quản lý cấu hình bảo mật",
        Audit.Abstractions.AuditPermission.View => "Tra cứu nhật ký",
        _ => "Quyền quản trị khác"
    };

    private static string? First(string text, params (string Mark, string Name)[] known) =>
        known.FirstOrDefault(item => text.Contains(item.Mark, StringComparison.Ordinal)).Name;
}
