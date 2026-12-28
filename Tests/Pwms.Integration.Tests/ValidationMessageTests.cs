using System.Text.RegularExpressions;
using BuildingBlocks.Web;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Pwms.Integration.Tests;

public sealed class ValidationMessageTests
{
    [Fact]
    public void Every_validator_uses_fixed_messages_without_input_placeholders()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Pwms.slnx"))) root = root.Parent!;
        var directories = new[] { "BuildingBlocks", "Modules" };
        var validatedFiles = 0;
        foreach (var folder in directories)
        foreach (var path in Directory.GetFiles(Path.Combine(root.FullName, folder), "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(path);
            if (!source.Contains("AbstractValidator<", StringComparison.Ordinal) && Path.GetFileName(path) != "RequestRules.cs")
                continue;

            validatedFiles++;
            Assert.DoesNotContain("{PropertyValue}", source);
            Assert.DoesNotContain("{ComparisonValue}", source);
            var messages = Regex.Matches(source, @"\.WithMessage\(");
            var literals = Regex.Matches(source, "\\.WithMessage\\(\\s*\"[^\"]*\"\\s*\\)");
            Assert.True(messages.Count == literals.Count, Path.GetRelativePath(root.FullName, path));
        }
        Assert.True(validatedFiles >= 15);
    }

    [Fact]
    public void Default_fluentvalidation_message_is_vietnamese_and_does_not_include_values()
    {
        new ServiceCollection().AddControllers().AddRequestValidation();
        var validator = new InlineValidator<SecretForm>();
        validator.RuleFor(x => x.Confirmation).Equal(x => x.SensitiveValue);
        var result = validator.Validate(new SecretForm("known-secret-value", "other-secret"));
        Assert.Equal("vi", ValidatorOptions.Global.LanguageManager.Culture?.Name);
        Assert.Equal("Giá trị xác nhận không khớp", Assert.Single(result.Errors).ErrorMessage);
    }

    private sealed record SecretForm(string SensitiveValue, string Confirmation);
}
