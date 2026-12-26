using Authentication.Application.Features.CreateAdmin;
using Authentication.Infrastructure;
using BuildingBlocks.Exceptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Authentication.Presentation;

public static class CreateAdminCommand
{
    public static async Task<int> Run(IServiceProvider services, IConfiguration config, TextReader input,
        TextWriter output, TextWriter error, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var request = new CreateAdminRequest(
            Read("UserName", "Tên đăng nhập"), Read("Email", "Email"),
            Read("EmployeeCode", "Mã nhân viên"), Read("FullName", "Họ tên"), Read("Department", "Bộ phận"));
        var validation = await scope.ServiceProvider.GetRequiredService<RequestValidator>().ValidateAsync(request, ct);
        if (validation.Count > 0)
        {
            foreach (var issue in validation) await error.WriteLineAsync(issue.ErrorMessage);
            return 1;
        }

        try
        {
            var password = await scope.ServiceProvider.GetRequiredService<CreateAdminHandler>().Execute(request, ct);
            await output.WriteLineAsync("Mật khẩu tạm: " + password);
            return 0;
        }
        catch (AppException ex)
        {
            await error.WriteLineAsync(ex.Message);
            return 1;
        }

        string Read(string key, string prompt)
        {
            if (config[$"CreateAdmin:{key}"] is { } value) return value;
            output.WriteLine(prompt);
            return input.ReadLine() ?? string.Empty;
        }
    }
}
