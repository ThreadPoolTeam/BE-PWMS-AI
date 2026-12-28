using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Pwms.Architecture.Tests;

/// <summary>Scans the Modules folder, so a new module is checked without editing these tests.</summary>
public sealed class ModuleRulesTests
{
    private static readonly string ModulesPath = Path.Combine(FindRoot(), "Modules");

    // Layers are folders in one project, so the compiler cannot stop a wrong reference. These patterns do.
    private static readonly Dictionary<string, string> ForbiddenInLayer = new()
    {
        ["Domain"] = @"\.(Application|Infrastructure|Presentation)\b|Microsoft\.EntityFrameworkCore|Microsoft\.AspNetCore\.(Mvc|Http)|Pwms\.Persistence",
        ["Application"] = @"\.(Infrastructure|Presentation)\b|Microsoft\.EntityFrameworkCore|Microsoft\.AspNetCore\.(Mvc|Http)",
        ["Infrastructure"] = @"\.Presentation\b",
        ["Presentation"] = @"\.Infrastructure\b",
    };

    [Fact]
    public void Modules_reference_other_modules_only_through_abstractions()
    {
        var projects = Directory.GetFiles(ModulesPath, "*.csproj", SearchOption.AllDirectories);
        Assert.NotEmpty(projects);

        var violations = projects.SelectMany(path => XDocument.Load(path).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')))
            .Where(target => !IsAllowedReference(Path.GetFileNameWithoutExtension(path), target))
            .Select(target => $"{Path.GetFileNameWithoutExtension(path)} -> {target}"));

        Assert.Empty(violations);
    }

    [Fact]
    public void Layers_do_not_use_outer_layers()
    {
        var violations = Directory.GetFiles(ModulesPath, "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path: path, Parts: Path.GetRelativePath(ModulesPath, path).Split(Path.DirectorySeparatorChar)))
            .Where(file => file.Parts.Length > 2)
            .SelectMany(file => ForbiddenUsings(file.Parts[1], File.ReadAllText(file.Path))
                .Select(line => $"{string.Join('/', file.Parts)}: {line}"));

        Assert.Empty(violations);
    }

    [Theory]
    [InlineData("Authentication")]
    [InlineData("Audit")]
    public void Each_use_case_keeps_its_handler_in_the_application_feature(string module)
    {
        var features = Directory.GetDirectories(Path.Combine(ModulesPath, module, "Application", "Features"));
        Assert.NotEmpty(features);
        foreach (var feature in features)
        {
            var name = Path.GetFileName(feature);
            var expected = Path.Combine(feature, name + "Handler.cs");
            Assert.True(File.Exists(expected), expected);
            Assert.Contains($"class {name}Handler", File.ReadAllText(expected));
        }

        var implementationLayer = Path.Combine(ModulesPath, module, "Infrastructure");
        Assert.Empty(Directory.GetFiles(implementationLayer, "*Handler.cs", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("Placement", "Contracts.Abstractions", true)]
    [InlineData("Placement", "Contracts", false)]
    [InlineData("Placement", "Pwms.Persistence", true)]
    [InlineData("Placement.Abstractions", "Pwms.Persistence", false)]
    public void Reference_rule_accepts_and_rejects(string source, string target, bool expected) =>
        Assert.Equal(expected, IsAllowedReference(source, target));

    [Theory]
    [InlineData("Domain", "using Placement.Application.Features;", false)]
    [InlineData("Domain", "using Placement.Domain.Entities;", true)]
    [InlineData("Application", "using Microsoft.EntityFrameworkCore;", false)]
    [InlineData("Application", "using Placement.Domain.Entities;", true)]
    [InlineData("Infrastructure", "using Microsoft.EntityFrameworkCore;", true)]
    [InlineData("Presentation", "using Placement.Application.Features;", true)]
    public void Layer_rule_accepts_and_rejects(string layer, string code, bool allowed) =>
        Assert.Equal(allowed, !ForbiddenUsings(layer, code).Any());

    private static bool IsAllowedReference(string source, string target) =>
        !source.EndsWith(".Abstractions", StringComparison.Ordinal)
        && (target is "BuildingBlocks" or "Pwms.Persistence" || target.EndsWith(".Abstractions", StringComparison.Ordinal));

    private static IEnumerable<string> ForbiddenUsings(string layer, string code) =>
        ForbiddenInLayer.TryGetValue(layer, out var forbidden)
            ? code.Split('\n').Select(line => line.Trim())
                .Where(line => Regex.IsMatch(line, @"^(global )?using\s") && Regex.IsMatch(line, forbidden))
            : [];

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "Pwms.slnx"))) directory = directory.Parent!;
        return directory.FullName;
    }
}
