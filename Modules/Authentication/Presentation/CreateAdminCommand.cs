using System.Text;
using Authentication.Application.Features.CreateAdmin;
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
            Read("Email", "Email"), Read("EmployeeCode", "Mã nhân viên"), Read("FullName", "Họ tên"),
            Read("Department", "Bộ phận"), Read("Password", "Mật khẩu", secret: true),
            Read("ConfirmPassword", "Nhập lại mật khẩu", secret: true));
        var validation = await scope.ServiceProvider.GetRequiredService<RequestValidator>().ValidateAsync(request, ct);
        if (validation.Count > 0)
        {
            foreach (var issue in validation) await error.WriteLineAsync(issue.ErrorMessage);
            return 1;
        }

        try
        {
            await scope.ServiceProvider.GetRequiredService<CreateAdminHandler>().Execute(request, ct);
            await output.WriteLineAsync("Đã tạo quản trị viên. Đăng nhập bằng email và mật khẩu vừa nhập.");
            return 0;
        }
        catch (AppException ex)
        {
            await error.WriteLineAsync(ex.Message);
            foreach (var message in ex.Errors?.Values.SelectMany(messages => messages) ?? [])
                await error.WriteLineAsync(message);
            return 1;
        }

        string Read(string key, string prompt, bool secret = false)
        {
            if (config[$"CreateAdmin:{key}"] is { } value) return value;
            output.WriteLine(prompt);
            return (secret && input == Console.In && !Console.IsInputRedirected ? ReadHidden() : input.ReadLine()) ?? string.Empty;
        }
    }

    private static string ReadHidden()
    {
        var typed = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        {
            if (key.Key == ConsoleKey.Backspace) typed.Length = Math.Max(0, typed.Length - 1);
            else if (!char.IsControl(key.KeyChar)) typed.Append(key.KeyChar);
        }
        return typed.ToString();
    }
}
