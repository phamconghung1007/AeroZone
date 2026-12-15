using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure.Messaging;

// The .NET startup hook runs only in the separate Kestrel process started by the browser fixture.
internal static class StartupHook
{
    internal static void Initialize()
    {
        var value = Environment.GetEnvironmentVariable("AEROZONE_BROWSER_FIXTURE_CLOCK");
        var utc = DateTimeOffset.ParseExact(value!, "O", CultureInfo.InvariantCulture).ToUniversalTime();
        DiagnosticListener.AllListeners.Subscribe(new Observer<DiagnosticListener>(listener =>
        {
            if (listener.Name != "Microsoft.Extensions.Hosting")
                return;

            listener.Subscribe(new Observer<KeyValuePair<string, object?>>(entry =>
            {
                if (entry is { Key: "HostBuilding", Value: IHostBuilder host })
                    host.ConfigureServices(services =>
                    {
                        services.AddSingleton<TimeProvider>(new BrowserClock(utc));
                        if (Environment.GetEnvironmentVariable("AEROZONE_BROWSER_SMS_SINK") is { } sink)
                        {
                            services.RemoveAll<ISmsSender>();
                            services.AddSingleton<ISmsSender>(new FakeSmsSender(capture: message =>
                                File.WriteAllText(sink, message.Body[^6..])));
                        }
                    });
            }));
        }));
    }

    private sealed class BrowserClock(DateTimeOffset utc) : TimeProvider
    {
        private readonly long started = Stopwatch.GetTimestamp();

        public override DateTimeOffset GetUtcNow() => utc + Stopwatch.GetElapsedTime(started);
    }

    private sealed class Observer<T>(Action<T> onNext) : IObserver<T>
    {
        public void OnNext(T value) => onNext(value);
        public void OnCompleted() { }
        public void OnError(Exception error) { }
    }
}
