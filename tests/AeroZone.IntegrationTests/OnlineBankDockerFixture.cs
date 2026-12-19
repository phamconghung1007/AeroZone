using System.Diagnostics;
using System.Globalization;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AeroZone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    private async Task VerifyBankQrInDockerAsync(AppDbContext db, WebApplicationFactory<Program> host, ScheduleSeed seed)
    {
        if (Environment.GetEnvironmentVariable("AEROZONE_VIETQR_LINUX_IMAGE") is not { Length: > 0 } image)
            return;
        Assert.Equal("linux", await DockerAsync(["image", "inspect", "--format", "{{.Os}}", image]));
        var name = $"aerozone-az023-qr-{Guid.NewGuid():N}";
        var network = name + "-bridge";
        var sqlContainer = fixture.ContainerId;
        var path = Directory.CreateTempSubdirectory("aerozone-az023-qr-");
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var hosts = new SubjectAlternativeNameBuilder();
        hosts.AddDnsName("localhost");
        request.CertificateExtensions.Add(hosts.Build());
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        var pfx = Path.Combine(path.FullName, "localhost.pfx");
        await File.WriteAllBytesAsync(pfx, cert.Export(X509ContentType.Pfx, password));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(pfx, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        try
        {
            var config = host.Services.GetRequiredService<IConfiguration>();
            var sql = new SqlConnectionStringBuilder(config.GetConnectionString("Default"));
            Assert.StartsWith("AeroZoneDb_Test_", sql.InitialCatalog);
            var port = sql.DataSource.Split(',')[^1];
            Assert.True(int.TryParse(port, out var dbPort) && dbPort != 14330);
            // SQL is published on the Docker host loopback for the test process.
            // Web uses a separate fixture bridge to reach SQL without exposing that port.
            await DockerAsync(["network", "create", network]);
            await DockerAsync(["network", "connect", "--alias", "fixture-sql", network, sqlContainer]);
            sql.DataSource = "fixture-sql,1433";
            var settings = new Dictionary<string, string>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["ASPNETCORE_URLS"] = "https://+:8443",
                ["ASPNETCORE_Kestrel__Certificates__Default__Path"] = "/tls/localhost.pfx",
                ["ASPNETCORE_Kestrel__Certificates__Default__Password"] = password,
                ["Authentication__DevelopmentKeyDirectory"] = "/var/lib/aerozone/keys",
                ["ConnectionStrings__Default"] = sql.ConnectionString,
                ["Workers__Enabled"] = "false",
                ["OnlineBankPayments__Mode"] = "Fake",
                [$"OnlineBankPayments__Accounts__{seed.BranchId}"] = DemoAccount
            };
            await DockerAsync(["run", "-d", "--name", name, "--network", network,
                "-p", "127.0.0.1::8443", "--mount", $"type=bind,source={pfx},target=/tls/localhost.pfx,readonly",
                .. settings.Keys.SelectMany(setting => new[] { "--env", setting }), image], settings);
            var mapped = await DockerAsync(["port", name, "8443/tcp"]);
            using var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                ServerCertificateCustomValidationCallback = (_, server, _, errors) =>
                {
                    if (server is null ||
                        (errors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) != 0)
                        return false;
                    using var chain = new X509Chain();
                    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                    chain.ChainPolicy.CustomTrustStore.Add(cert);
                    return chain.Build(server);
                }
            };
            using var client = new HttpClient(handler)
            {
                BaseAddress = new Uri($"https://localhost:{mapped.Split(':')[^1]}"),
                Timeout = TimeSpan.FromSeconds(10)
            };
            using var start = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            while (true)
            {
                try
                {
                    using var ready = await client.GetAsync("/health/ready", start.Token);
                    if (ready.IsSuccessStatusCode) break;
                }
                catch (HttpRequestException) when (!start.IsCancellationRequested) { }
                await Task.Delay(300, start.Token);
            }
            await SignInAsync(client, "customer1");
            var day = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(3);
            var draft = await OpenOnlineDraft(client, seed, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            using var confirmation = await PostAsync(client, OnlineConfirmPath, draft.Token, BankFields(draft));
            Assert.Equal(System.Net.HttpStatusCode.Redirect, confirmation.StatusCode);
            var booking = await db.Bookings.AsNoTracking().SingleAsync(x => x.StartTime == day.AddHours(16.5) && x.PayRef != null);
            using var qr = await client.GetAsync($"/portal/bookings/{booking.Id}/qr.png");
            qr.EnsureSuccessStatusCode();
            var png = await qr.Content.ReadAsByteArrayAsync();
            VietQrTests.AssertPayload(VietQrTests.DecodePng(png), "000000", DemoAccount, booking.DepositAmount, booking.PayRef!);

            var outputFiles = await DockerAsync(["exec", name, "sh", "-ec",
                "test ! -f /app/zxing.dll && test ! -f /app/ZXing.Net.dll && " +
                "test -z \"$(find /app -iname '*zxing*' -print -quit)\" && " +
                "test -z \"$(find /lib /usr/lib -iname '*gdiplus*' -print -quit)\" && dotnet --list-runtimes"]);
            Assert.Contains("Microsoft.AspNetCore.App 8.0.34", outputFiles);
            output.WriteLine($"AZ-023 Docker Web Linux served {png.Length} PNG bytes over HTTPS. ZXing decoded exact EMV payload and CRC.");
        }
        finally
        {
            await DockerAsync(["rm", "-f", name], allowFailure: true);
            await DockerAsync(["network", "disconnect", network, sqlContainer], allowFailure: true);
            await DockerAsync(["network", "rm", network], allowFailure: true);
            path.Delete(recursive: true);
        }
    }

    private static async Task<string> DockerAsync(string[] args, IReadOnlyDictionary<string, string>? settings = null,
        bool allowFailure = false)
    {
        var start = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        if (settings is not null)
            foreach (var pair in settings) start.Environment[pair.Key] = pair.Value;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start Docker.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await process.WaitForExitAsync(timeout.Token);
        var result = (await stdout).Trim();
        _ = await stderr;
        if (!allowFailure && process.ExitCode != 0)
            throw new InvalidOperationException($"Docker {args[0]} failed with status {process.ExitCode}.");
        return result;
    }
}
