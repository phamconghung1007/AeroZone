using System.Reflection;
using System.Xml.Linq;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Time;
using AeroZone.Web.Controllers;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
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
        var assembly = typeof(VietnamClock).Assembly;
        var keyPersistence = typeof(DataProtectionKey).Assembly.GetName().Name;
        Assert.Equal("Microsoft.NET.Sdk", (string?)ReadProject("Infrastructure").Attribute("Sdk"));
        Assert.DoesNotContain(DeclaredDependencies(ReadProject("Infrastructure")),
            dependency => IsAspNetCore(dependency) && dependency != keyPersistence);
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(),
            dependency => IsAspNetCore(dependency.Name!) && dependency.Name != keyPersistence);
        AssertNoTypeDependsOn(assembly, "AeroZone.Web");

        var result = Types.InAssembly(assembly)
            .That().DoNotHaveName(nameof(AppDbContext), "DataProtectionKeyConfiguration")
            .ShouldNot().HaveDependencyOn("Microsoft.AspNetCore")
            .GetResult();
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void AppDbContextIsTheSingleApplicationContext()
    {
        Assembly[] applicationAssemblies =
            [typeof(Role).Assembly, typeof(IClock).Assembly, typeof(AppDbContext).Assembly, typeof(Program).Assembly];
        var contexts = applicationAssemblies.SelectMany(assembly => assembly.GetTypes())
            .Where(type => typeof(DbContext).IsAssignableFrom(type));
        Assert.Equal(typeof(AppDbContext), Assert.Single(contexts));
        AssertNoTypeDependsOn(typeof(Program).Assembly, "Microsoft.AspNetCore.DataProtection.EntityFrameworkCore");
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

    private static bool IsAspNetCore(string name) =>
        name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal);

    private static bool IsFrameworkDependency(string name) =>
        IsAspNetCore(name) || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal);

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
