using System.Reflection;
using System.Xml.Linq;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Infrastructure.Time;
using AeroZone.Web.Controllers;
using NetArchTest.Rules;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class ArchitectureTests
{
    [Fact]
    public void ProjectReferencesFollowTheFourLayerDependencyDirection()
    {
        AssertProjectReferences("Domain");
        AssertProjectReferences("Application", "Domain");
        AssertProjectReferences("Infrastructure", "Application", "Domain");
        AssertProjectReferences("Web", "Application", "Domain", "Infrastructure");
    }

    [Fact]
    public void InnerProjectsDoNotImportAspNetCoreOrEfCore()
    {
        foreach (var assembly in new[] { typeof(Role).Assembly, typeof(IClock).Assembly })
        {
            var layer = assembly.GetName().Name!["AeroZone.".Length..];
            Assert.Equal("Microsoft.NET.Sdk", (string?)ReadProject(layer).Attribute("Sdk"));
            Assert.DoesNotContain(DeclaredDependencies(ReadProject(layer)), IsFrameworkDependency);
            Assert.DoesNotContain(
                assembly.GetReferencedAssemblies().Select(reference => reference.Name!),
                IsFrameworkDependency);
        }
    }

    [Fact]
    public void InfrastructureDoesNotDependOnWeb()
    {
        Assert.DoesNotContain(DeclaredDependencies(ReadProject("Infrastructure")),
            dependency => dependency.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        AssertNoTypeDependsOn(typeof(VietnamClock).Assembly, "AeroZone.Web");
    }

    [Fact]
    public void ControllersUseNoInfrastructureTypes()
    {
        var result = Types.InAssembly(typeof(HomeController).Assembly)
            .That().ResideInNamespace("AeroZone.Web.Controllers")
            .ShouldNot().HaveDependencyOn("AeroZone.Infrastructure")
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    private static void AssertNoTypeDependsOn(Assembly assembly, string dependency)
    {
        var result = Types.InAssembly(assembly)
            .ShouldNot().HaveDependencyOn(dependency)
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    private static bool IsFrameworkDependency(string name) =>
        name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal);

    private static IEnumerable<string> DeclaredDependencies(XElement project) =>
        project.Descendants()
            .Where(element => element.Name.LocalName is "FrameworkReference" or "PackageReference")
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty);

    private static void AssertProjectReferences(string layer, params string[] allowedLayers)
    {
        var actual = ReadProject(layer).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((string?)reference.Attribute("Include")))
            .OrderBy(name => name, StringComparer.Ordinal);

        Assert.Equal(allowedLayers.Select(name => $"AeroZone.{name}"), actual);
    }

    private static XElement ReadProject(string layer)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AeroZone.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return XElement.Load(Path.Combine(directory.FullName, "src", $"AeroZone.{layer}", $"AeroZone.{layer}.csproj"));
    }
}
