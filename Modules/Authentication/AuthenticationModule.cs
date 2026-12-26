using System.Security.Claims;
using System.Threading.RateLimiting;
using Audit.Abstractions;
using BuildingBlocks.Security;
using Authentication.Application;
using Authentication.Application.Features.ForgotPassword;
using Authentication.Application.Features.Login;
using Authentication.Application.Features.Logout;
using Authentication.Application.Features.RefreshSession;
using Authentication.Application.Features.ResetPassword;
using Authentication.Infrastructure;
using Authentication.Infrastructure.Configurations;
using Authentication.Domain;
using Authentication.Presentation;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pwms.Persistence;
using Authentication.Application.Features.GetProfile;
using Authentication.Application.Features.UpdateProfile;
using Authentication.Application.Features.ChangePassword;
using Authentication.Application.Features.ListSessions;
using Authentication.Application.Features.RevokeSession;
using Authentication.Application.Features.GetAvatar;
using Authentication.Application.Features.UpdateAvatar;
using Authentication.Application.Features.DeleteAvatar;
using Authentication.Application.Features.ListUsers;
using Authentication.Application.Features.GetUser;
using Authentication.Application.Features.CreateUser;
using Authentication.Application.Features.UpdateUser;
using Authentication.Application.Features.AssignUserRoles;
using Authentication.Application.Features.DeactivateUser;
using Authentication.Application.Features.ActivateUser;
using Authentication.Application.Features.UnlockUser;
using Authentication.Application.Features.AdminResetPassword;
using Authentication.Application.Features.RevokeUserSessions;
using Authentication.Application.Features.ResendInvitation;
using Authentication.Application.Features.ListRoles;
using Authentication.Application.Features.GetRole;
using Authentication.Application.Features.CloneRole;
using Authentication.Application.Features.UpdateRole;
using Authentication.Application.Features.SetRolePermissions;
using Authentication.Application.Features.DeactivateRole;
using Authentication.Application.Features.ActivateRole;
using Authentication.Application.Features.ListPermissions;
using Authentication.Application.Features.GetSecuritySettings;
using Authentication.Application.Features.UpdateSecuritySettings;
using Authentication.Application.Features.ListSecurityRevisions;
using Authentication.Application.Features.RestoreSecurityRevision;
using Authentication.Application.Features.SendEmailVerification;
using Authentication.Application.Features.ConfirmEmailVerification;
using Authentication.Application.Features.VerifyPasswordResetOtp;
using Authentication.Application.Features.GetImportTemplate;
using Authentication.Application.Features.ImportUsers;
using Authentication.Application.Features.GetUserImport;

namespace Authentication;

public static class AuthenticationModule
{
    public const string LoginLimit = "login";
    public const string OtpLimit = "otp";
    public const string ImportLimit = "import";

    public static IServiceCollection AddAuthenticationModule(this IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<IdentityDbContext>();
        services.AddModuleValidators(typeof(AuthenticationModule));
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddSingleton<ILookupNormalizer, UpperInvariantLookupNormalizer>();
        services.AddSingleton<DummyPassword>();
        services.AddScoped<IdentityQueries>();
        services.AddScoped<UserDirectory>();
        services.AddScoped<Passwords>();
        services.AddScoped<Sessions>();
        services.AddScoped<AdminGuard>();
        services.AddScoped<IdentityAudit>();
        services.AddScoped<OtpCodes>();
        services.AddScoped<Invitations>();
        services.AddScoped<ImportWorkbook>();
        services.AddScoped<CreateAdminHandler>();
        services.AddSingleton<IFileStorage, DiskAvatarStorage>();
        services.Configure<SmtpSettings>(config.GetSection("Smtp"));
        services.AddSingleton<IIdentityMailSender, IdentityMailSender>();
        services.AddScoped<IdentityMailDelivery>();
        services.AddHostedService<IdentityMailWorker>();
        services.AddScoped<ILogin, LoginHandler>();
        services.AddScoped<IRefreshSession, RefreshSessionHandler>();
        services.AddScoped<ILogout, LogoutHandler>();
        services.AddScoped<IForgotPassword, ForgotPasswordHandler>();
        services.AddScoped<IResetPassword, ResetPasswordHandler>();
        services.AddScoped<ProfileHandler>();
        services.AddScoped<IGetProfile>(s => s.GetRequiredService<ProfileHandler>());
        services.AddScoped<IUpdateProfile>(s => s.GetRequiredService<ProfileHandler>());
        services.AddScoped<IChangePassword>(s => s.GetRequiredService<ProfileHandler>());
        services.AddScoped<IListSessions>(s => s.GetRequiredService<ProfileHandler>());
        services.AddScoped<IRevokeSession>(s => s.GetRequiredService<ProfileHandler>());
        services.AddScoped<AvatarHandler>();
        services.AddScoped<IGetAvatar>(s => s.GetRequiredService<AvatarHandler>());
        services.AddScoped<IUpdateAvatar>(s => s.GetRequiredService<AvatarHandler>());
        services.AddScoped<IDeleteAvatar>(s => s.GetRequiredService<AvatarHandler>());
        services.AddScoped<UserAdministration>();
        services.AddScoped<IListUsers>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<IGetUser>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<ICreateUser>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<IUpdateUser>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<IAssignUserRoles>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<IDeactivateUser>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<IActivateUser>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<IUnlockUser>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<IAdminResetPassword>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<IRevokeUserSessions>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<IResendInvitation>(s => s.GetRequiredService<UserAdministration>());
        services.AddScoped<RoleAdministration>();
        services.AddScoped<IListRoles>(s => s.GetRequiredService<RoleAdministration>());
        services.AddScoped<IGetRole>(s => s.GetRequiredService<RoleAdministration>());
        services.AddScoped<ICloneRole>(s => s.GetRequiredService<RoleAdministration>());
        services.AddScoped<IUpdateRole>(s => s.GetRequiredService<RoleAdministration>());
        services.AddScoped<ISetRolePermissions>(s => s.GetRequiredService<RoleAdministration>());
        services.AddScoped<IDeactivateRole>(s => s.GetRequiredService<RoleAdministration>());
        services.AddScoped<IActivateRole>(s => s.GetRequiredService<RoleAdministration>());
        services.AddScoped<IListPermissions>(s => s.GetRequiredService<RoleAdministration>());
        services.AddScoped<SettingsAdministration>();
        services.AddScoped<IGetSecuritySettings>(s => s.GetRequiredService<SettingsAdministration>());
        services.AddScoped<IUpdateSecuritySettings>(s => s.GetRequiredService<SettingsAdministration>());
        services.AddScoped<IListSecurityRevisions>(s => s.GetRequiredService<SettingsAdministration>());
        services.AddScoped<IRestoreSecurityRevision>(s => s.GetRequiredService<SettingsAdministration>());
        services.AddScoped<EmailVerificationHandler>();
        services.AddScoped<ISendEmailVerification>(s => s.GetRequiredService<EmailVerificationHandler>());
        services.AddScoped<IConfirmEmailVerification>(s => s.GetRequiredService<EmailVerificationHandler>());
        services.AddScoped<IVerifyPasswordResetOtp>(s => s.GetRequiredService<EmailVerificationHandler>());
        services.AddScoped<UserImportHandler>();
        services.AddScoped<IGetImportTemplate>(s => s.GetRequiredService<UserImportHandler>());
        services.AddScoped<IImportUsers>(s => s.GetRequiredService<UserImportHandler>());
        services.AddScoped<IGetUserImport>(s => s.GetRequiredService<UserImportHandler>());

        AddCookieSecurity(services);
        AddRateLimits(services);
        return services;
    }

    public static IApplicationBuilder UseAccountSetupGate(this IApplicationBuilder app)
    {
        _ = app.ApplicationServices.GetRequiredService<DummyPassword>().Hash;
        return app.UseMiddleware<AccountSetupGate>();
    }

    private static void AddCookieSecurity(IServiceCollection services)
    {
        services.AddScoped<SessionCookieEvents>();
        services.AddAuthentication(SessionCookies.Scheme).AddCookie(SessionCookies.Scheme, options =>
        {
            options.Cookie.Name = SessionCookies.AccessName;
            options.Cookie.Path = "/";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.SlidingExpiration = false;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(15);
            options.EventsType = typeof(SessionCookieEvents);
        });

        services.AddOptions<CookieAuthenticationOptions>(SessionCookies.Scheme).Configure<TimeProvider>(
            (options, clock) => options.TimeProvider = clock);
        services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfProtectionMiddleware.TokenHeader;
            options.SuppressReadingTokenFromFormBody = true;
            options.Cookie.Name = "__Host-pwms-csrf";
            options.Cookie.Path = "/";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.HttpOnly = true;
        });

        services.AddAuthorization(options =>
        {
            options.AddPolicy(Access.SignedIn, p => p.RequireAuthenticatedUser());
            foreach (var permission in new[] { Access.UserManage, Access.RoleManage, Access.ConfigManage, AuditPermission.View })
                options.AddPolicy(permission, p => p.RequireClaim(Access.PermissionClaim, permission));
            options.AddPolicy(Access.ReadRoles, p => p.RequireClaim(Access.PermissionClaim, Access.UserManage, Access.RoleManage));
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAssertion(context =>
                context.User.Identity?.IsAuthenticated == true ||
                context.Resource is HttpContext request &&
                (request.GetEndpoint() is null || request.GetEndpoint()?.DisplayName == "405 HTTP Method Not Supported")).Build();
        });
    }

    private static void AddRateLimits(IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay)
                    ? Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture) : "60";
                return ValueTask.CompletedTask;
            };
            options.AddPolicy(LoginLimit, context => Window(Ip(context), 10, 60, 12));
            options.AddPolicy(OtpLimit, context => Window(Ip(context), 30, 60, 12));
            options.AddPolicy(ImportLimit, context =>
                Window(context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? Ip(context), 10, 60, 12));
        });

    private static string Ip(HttpContext context) =>
        context.Connection.RemoteIpAddress?.MapToIPv4IfMapped().ToString() ?? "unknown";

    private static RateLimitPartition<string> Window(string key, int limit, int seconds, int segments) =>
        RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromSeconds(seconds),
            SegmentsPerWindow = segments,
            AutoReplenishment = true,
            QueueLimit = 0,
        });
}
