using Authentication.Application;
using Authentication.Application.Features.ConfirmAuthenticatorSetup;
using Authentication.Application.Features.ForgetDevices;
using Authentication.Application.Features.GetTwoStep;
using Authentication.Application.Features.ReplaceRecoveryCodes;
using Authentication.Application.Features.ResendLoginCode;
using Authentication.Application.Features.ResetTwoStep;
using Authentication.Application.Features.StartAuthenticatorSetup;
using Authentication.Application.Features.VerifyLogin;
using Authentication.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Authentication;

internal static class SignInProtectionRegistration
{
    public static void AddSignInProtection(this IServiceCollection services)
    {
        services.AddSingleton(s => SignInProtection.Read(s.GetRequiredService<IConfiguration>(),
            s.GetRequiredService<IHostEnvironment>().IsDevelopment()));
        services.AddSingleton<TurnstileHealth>();
        services.AddHttpClient(Turnstile.ClientName, client => client.Timeout = TimeSpan.FromSeconds(5))
            .RemoveAllLoggers();
        services.AddScoped<IHumanCheck, Turnstile>();
        services.AddScoped<ILoginFailures, LoginFailures>();
        services.AddScoped<TwoStepStore>();
        services.AddScoped<ITwoStepStore>(s => s.GetRequiredService<TwoStepStore>());
        services.AddScoped<SecurityAlerts>();
        services.AddScoped<ISecurityAlerts>(s => s.GetRequiredService<SecurityAlerts>());
        services.AddScoped<ISecurityNotices, SecurityNotices>();
        services.AddScoped<LoginAttempts>();
        services.AddScoped<LoginSteps>();
        services.AddScoped<AdministratorChanges>();
        services.AddScoped<PasswordNotice>();
        services.AddScoped<IVerifyLogin, VerifyLoginHandler>();
        services.AddScoped<IResendLoginCode, ResendLoginCodeHandler>();
        services.AddScoped<IStartAuthenticatorSetup, StartAuthenticatorSetupHandler>();
        services.AddScoped<IConfirmAuthenticatorSetup, ConfirmAuthenticatorSetupHandler>();
        services.AddScoped<IResetTwoStep, ResetTwoStepHandler>();
        services.AddScoped<IGetTwoStep, GetTwoStepHandler>();
        services.AddScoped<IForgetDevices, ForgetDevicesHandler>();
        services.AddScoped<IReplaceRecoveryCodes, ReplaceRecoveryCodesHandler>();
        services.AddHostedService<SecurityMaintenanceWorker>();

        // A fixed name and place, so that replacing the server or container does not make stored secrets unreadable.
        services.AddDataProtection().SetApplicationName("PWMS-AI");
        services.AddOptions<KeyManagementOptions>().Configure<IConfiguration, ILoggerFactory>((options, config, logs) =>
        {
            if (config[SignInProtection.KeysPathSetting] is { Length: > 0 } path)
                options.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(path), logs);
        });
    }
}
