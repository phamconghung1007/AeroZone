using System.Reflection;
using Microsoft.AspNetCore.SignalR;
using Xunit;
using Xunit.Abstractions;

namespace AeroZone.IntegrationTests;

public sealed class AspNetRuntimeTests(ITestOutputHelper output)
{
    [Fact]
    public void MvcHostUsesPatchedSharedSignalRAssemblies()
    {
        using var factory = new AeroZoneWebApplicationFactory();
        using var client = factory.CreateClient();
        var signalr = typeof(Hub).Assembly;
        var release = signalr.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
        Assert.Equal(new Version(8, 0, 34), Version.Parse(release));
        Assert.Equal(new Version(8, 0, 34), Environment.Version);
        Assert.Equal("Microsoft.AspNetCore.App", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(signalr.Location))));
        output.WriteLine($"MVC loaded SignalR {release} from the shared runtime.");
    }
}
