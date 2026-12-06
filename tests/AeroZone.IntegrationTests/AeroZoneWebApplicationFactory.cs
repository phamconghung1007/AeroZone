using System.Collections.Concurrent;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;

namespace AeroZone.IntegrationTests;

public sealed class AeroZoneWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Workers:Enabled"] = "false" }));
        builder.ConfigureLogging(logging =>
        {
            if (OperatingSystem.IsWindows())
            {
                logging.AddFilter<EventLogLoggerProvider>(null, LogLevel.None);
            }
        });
        builder.ConfigureServices(services => services.Configure<KeyManagementOptions>(options =>
            options.XmlRepository = new InMemoryKeyRepository()));
    }

    private sealed class InMemoryKeyRepository : IXmlRepository
    {
        private readonly ConcurrentQueue<XElement> keys = new();

        public IReadOnlyCollection<XElement> GetAllElements() => keys.ToArray();

        public void StoreElement(XElement element, string friendlyName) => keys.Enqueue(new XElement(element));
    }
}
