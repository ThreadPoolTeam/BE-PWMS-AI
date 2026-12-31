using Authentication.Application.Features.ResetTwoStep;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Authentication.Presentation;

/// <summary>For the last administrator who lost both the phone and the recovery codes.</summary>
public static class ResetTwoStepCommand
{
    public static async Task<int> Run(IServiceProvider services, IConfiguration config, TextReader input,
        TextWriter output, TextWriter error, CancellationToken ct = default)
    {
        var email = await Read("Email", "Email của tài khoản cần đặt lại");
        var reason = await Read("Reason", "Lý do");
        if (!RequestRules.IsEmail(email) || string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
        {
            await error.WriteLineAsync("Cần nhập email hợp lệ và lý do không quá 500 ký tự.");
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        if (!await scope.ServiceProvider.GetRequiredService<IResetTwoStep>().ExecuteOnServer(email!, reason, ct))
        {
            await error.WriteLineAsync("Không tìm thấy tài khoản, hoặc tài khoản chưa cài ứng dụng xác thực.");
            return 1;
        }

        await output.WriteLineAsync("Đã đặt lại xác thực 2 bước. Lần đăng nhập tới sẽ hướng dẫn cài lại ứng dụng.");
        return 0;

        async Task<string?> Read(string key, string prompt)
        {
            if (config[$"ResetTwoStep:{key}"] is { } value) return value;
            await output.WriteLineAsync(prompt);
            return await input.ReadLineAsync(ct);
        }
    }
}
