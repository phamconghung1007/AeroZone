using System.Reflection;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;

namespace AeroZone.Web.Operations;

internal static class AspNetRuntime
{
    private static readonly Version Approved = new(8, 0, 34);

    internal static bool Verify(TextWriter report)
    {
        Assembly[] assemblies = [typeof(WebApplication).Assembly, typeof(HttpConnectionDispatcherOptions).Assembly,
            typeof(Hub).Assembly, typeof(JsonHubProtocol).Assembly, typeof(HubMessage).Assembly];
        report.WriteLine($"Loaded .NET runtime {Environment.Version}.");
        var valid = Environment.Version == Approved;
        foreach (var assembly in assemblies.Distinct())
        {
            var name = assembly.GetName().Name;
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
            report.WriteLine($"Loaded ASP.NET Core assembly {name} {version}.");
            var folder = Path.GetDirectoryName(assembly.Location);
            valid &= Version.TryParse(version, out var actual) && actual == Approved &&
                     Path.GetFileName(Path.GetDirectoryName(folder)) == "Microsoft.AspNetCore.App";
        }
        if (!valid)
            report.WriteLine("SignalR requires the approved paired ASP.NET Core and .NET shared runtimes 8.0.34.");
        return valid;
    }
}
