using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AeroZone.IntegrationTests;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class GoogleOidcTests(SqlServerFixture fixture)
{
    [Fact]
    public Task TrustedProviderValidatesCodeStateNonceAndTokenBeforeLinkedCustomerLogin() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await AuthenticationSqlTests.SeedAsync(db);
            var customer = await db.Users.SingleAsync(x => x.Username == "customer1");
            var external = new ExternalLogin
            {
                UserId = customer.Id, Provider = ExternalLoginProvider.Google,
                ProviderSubject = "LinkedSubject", CreatedAt = customer.CreatedAt
            };
            db.ExternalLogins.Add(external);
            await db.SaveChangesAsync();
            using var provider = new FakeProvider();
            using var root = new AeroZoneWebApplicationFactory();
            using var host = AuthenticationSqlTests.Configure(root,
                await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true), configure: builder =>
                {
                    builder.UseSetting("Authentication:Google:Enabled", "true")
                        .UseSetting("Authentication:Google:ClientId", FakeProvider.ClientId)
                        .UseSetting("Authentication:Google:ClientSecret", "fixture-only-secret");
                    builder.ConfigureServices(services => services.Configure<OpenIdConnectOptions>("Google", options =>
                    {
                        options.Authority = FakeProvider.Issuer;
                        options.Backchannel = new HttpClient(provider, disposeHandler: false);
                        options.TokenValidationParameters.ValidIssuers = [FakeProvider.Issuer];
                        var onFailure = options.Events.OnRemoteFailure;
                        options.Events.OnRemoteFailure = context =>
                        {
                            provider.Failure = context.Failure;
                            return onFailure(context);
                        };
                    }));
                });

            using (var client = AuthenticationSqlTests.NewClient(host))
            {
                var start = await StartAsync(client, remember: true);
                using var callback = await CallbackAsync(client, start, "valid");
                Assert.True(AuthenticationSqlTests.RedirectPath(callback) == "/portal/search",
                    $"Valid callback was rejected ({provider.Failure?.GetType().Name}: {provider.Failure?.Message}).");
                var cookie = AuthenticationSqlTests.Cookie(callback);
                Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase);
                var configured = host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<
                    Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>().Get("Cookies");
                var ticket = configured.TicketDataFormat.Unprotect(cookie.Split(';')[0].Split('=', 2)[1]);
                Assert.NotNull(ticket);
                Assert.Empty(ticket.Properties.GetTokens());
                Assert.Equal("Customer", ticket.Principal.FindFirst(ClaimTypes.Role)?.Value);
                Assert.Null(ticket.Principal.FindFirst("sub"));
                using var portal = await client.GetAsync("/portal/search");
                Assert.Equal(HttpStatusCode.OK, portal.StatusCode);
            }

            foreach (var mode in new[] { "unlinked", "issuer", "audience", "signature", "expired", "nonce", "state", "correlation" })
            {
                using var client = AuthenticationSqlTests.NewClient(host);
                using var other = AuthenticationSqlTests.NewClient(host);
                var start = await StartAsync(client);
                using var callback = await CallbackAsync(mode == "correlation" ? other : client, start, mode);
                Assert.Equal("/account/login?googleError=1", AuthenticationSqlTests.RedirectPath(callback));
                Assert.False(callback.Headers.TryGetValues("Set-Cookie", out var cookies) &&
                    cookies.Any(x => x.StartsWith("__Host-aerozone=", StringComparison.Ordinal)));
            }
            Assert.True(provider.DiscoveryCalled);
            Assert.True(provider.KeysCalled);
            Assert.Equal(7, provider.Exchanges);
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == "Authentication.GoogleLogin"));
            Assert.Equal(8, await db.AuditLogs.CountAsync(x => x.Action == "Authentication.GoogleFailed"));
            Assert.Equal(1, await db.ExternalLogins.CountAsync());
            Assert.Equal(11, await db.Users.CountAsync());
            await db.Entry(external).ReloadAsync();
            Assert.NotNull(external.LastLoginAt);
        });

    [Fact]
    public Task DatabaseRejectsWrongCaseInactiveLockedAndOperationsEvenWithLinkedSubject() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await AuthenticationSqlTests.SeedAsync(db);
            var customers = await db.Users.Where(x => x.Role == Role.Customer).OrderBy(x => x.Username).ToListAsync();
            var admin = await db.Users.SingleAsync(x => x.Username == "admin");
            customers[0].IsActive = false;
            customers[1].LockoutEnd = DateTime.Now.AddDays(1);
            customers[2].PasswordHash = null;
            foreach (var user in customers.Append(admin))
                db.ExternalLogins.Add(new ExternalLogin
                {
                    UserId = user.Id, Provider = ExternalLoginProvider.Google,
                    ProviderSubject = $"Subject-{user.Username}", CreatedAt = user.CreatedAt
                });
            await db.SaveChangesAsync();
            using var factory = new AeroZoneWebApplicationFactory();
            using var host = AuthenticationSqlTests.Configure(factory, await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true));
            using var scope = host.Services.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IAccountAuthentication>();
            foreach (var subject in new[] { "Subject-customer1", "Subject-customer2", "Subject-admin", "subject-customer3" })
                Assert.False((await service.LoginWithGoogleAsync(subject, Guid.NewGuid(), default)).IsSuccess);
            Assert.False((await service.LoginAsync("customer3", AuthenticationSqlTests.FixturePassword, Guid.NewGuid(), default)).IsSuccess);
            Assert.True((await service.LoginWithGoogleAsync("Subject-customer3", Guid.NewGuid(), default)).IsSuccess);
        });

    [Fact]
    public Task RegistrationLinkUnlinkAndPasswordSetupRequireValidatedGoogleAndOwnerProofs() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await AuthenticationSqlTests.SeedAsync(db);
            using var provider = new FakeProvider();
            using var root = new AeroZoneWebApplicationFactory();
            using var host = AuthenticationSqlTests.Configure(root,
                await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true), configure: builder =>
                {
                    builder.UseSetting("Authentication:Google:Enabled", "true")
                        .UseSetting("Authentication:Google:ClientId", FakeProvider.ClientId)
                        .UseSetting("Authentication:Google:ClientSecret", "fixture-only-secret");
                    builder.ConfigureServices(services => services.Configure<OpenIdConnectOptions>("Google", options =>
                    {
                        options.Authority = FakeProvider.Issuer;
                        options.Backchannel = new HttpClient(provider, disposeHandler: false);
                        options.TokenValidationParameters.ValidIssuers = [FakeProvider.Issuer];
                    }));
                });
            using var client = AuthenticationSqlTests.NewClient(host);
            const string register = "/account/register";
            async Task<Dictionary<string, Microsoft.Extensions.Primitives.StringValues>> Challenge(
                string path, string tokenPath, params KeyValuePair<string, string>[] fields)
            {
                using var challenge = await AuthenticationSqlTests.PostAsync(client, path,
                    await AuthenticationSqlTests.TokenAsync(client, tokenPath), fields);
                var query = QueryHelpers.ParseQuery(Assert.IsType<Uri>(challenge.Headers.Location).Query);
                Assert.Equal("S256", query["code_challenge_method"].ToString());
                return query;
            }

            var start = await Challenge(register + "/google", register);
            Assert.Equal("openid email", start["scope"].ToString());
            using var callback = await CallbackAsync(client, start, "signup");
            Assert.Equal(register, AuthenticationSqlTests.RedirectPath(callback));
            using var replay = await CallbackAsync(client, start, "signup");
            Assert.Equal("/account/login?googleError=1", AuthenticationSqlTests.RedirectPath(replay));
            using var joined = await AuthenticationSqlTests.PostAsync(client, register,
                await AuthenticationSqlTests.TokenAsync(client, register), [new("FullName", "Google fixture"), new("Role", "Admin")]);
            Assert.Equal("/account/login", AuthenticationSqlTests.RedirectPath(joined));
            var link = await db.ExternalLogins.AsNoTracking().SingleAsync();
            var guest = await db.Users.AsNoTracking().SingleAsync(x => x.Id == link.UserId);
            Assert.Equal(Role.Customer, guest.Role);
            Assert.Null(guest.PasswordHash);
            var profile = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == guest.Id);
            Assert.Equal("signup-fixture@gmail.com", profile.Email);
            Assert.NotNull(profile.EmailVerifiedAt);
            Assert.Null(profile.PhoneNumber);
            Assert.Equal(0, await db.VerificationChallenges.CountAsync());

            using var existing = await CallbackAsync(client, await Challenge(register + "/google", register), "signup");
            Assert.Equal("/portal/search", AuthenticationSqlTests.RedirectPath(existing));
            const string methods = "/account/methods";
            var proof = await Challenge(methods + "/password", methods);
            Assert.Equal("select_account", proof["prompt"].ToString());
            Assert.Contains("auth_time", proof["claims"].ToString());
            using var stale = await CallbackAsync(client, proof, "stale");
            Assert.Equal("/account/login?googleError=1", AuthenticationSqlTests.RedirectPath(stale));
            using var missingTime = await CallbackAsync(client, await Challenge(methods + "/password", methods), "missing-auth-time");
            Assert.Equal("/account/login?googleError=1", AuthenticationSqlTests.RedirectPath(missingTime));
            using var wrongOwner = await CallbackAsync(client, await Challenge(methods + "/password", methods), "fresh");
            Assert.Equal("/account/login?googleError=1", AuthenticationSqlTests.RedirectPath(wrongOwner));
            using var fresh = await CallbackAsync(client, await Challenge(methods + "/password", methods), "signup");
            Assert.Equal("/account/password", AuthenticationSqlTests.RedirectPath(fresh));
            const string password = "GoogleOnly9Password";
            using var changed = await AuthenticationSqlTests.PostAsync(client, "/account/password",
                await AuthenticationSqlTests.TokenAsync(client, "/account/password"), [new("Password", password), new("Confirmation", password)]);
            Assert.Equal("/account/login", AuthenticationSqlTests.RedirectPath(changed));

            using var login = await AuthenticationSqlTests.PostAsync(client, "/account/login",
                await AuthenticationSqlTests.TokenAsync(client), [new("Identifier", profile.Email!), new("Password", password)]);
            Assert.Equal("/portal/search", AuthenticationSqlTests.RedirectPath(login));
            using var missing = await AuthenticationSqlTests.PostAsync(client, methods + "/unlink",
                await AuthenticationSqlTests.TokenAsync(client, methods), [new("CurrentPassword", "incorrect")]);
            Assert.Equal(methods, AuthenticationSqlTests.RedirectPath(missing));
            using var unlink = await CallbackAsync(client, await Challenge(methods + "/unlink", methods,
                new KeyValuePair<string, string>("CurrentPassword", password)), "signup");
            Assert.Equal("/account/login", AuthenticationSqlTests.RedirectPath(unlink));
            Assert.Empty(await db.ExternalLogins.ToListAsync());

            using var relogin = await AuthenticationSqlTests.PostAsync(client, "/account/login",
                await AuthenticationSqlTests.TokenAsync(client), [new("Identifier", profile.Email!), new("Password", password)]);
            Assert.Equal("/portal/search", AuthenticationSqlTests.RedirectPath(relogin));
            using var linked = await CallbackAsync(client, await Challenge(methods + "/link", methods,
                new KeyValuePair<string, string>("CurrentPassword", password)), "fresh");
            Assert.Equal("/account/login", AuthenticationSqlTests.RedirectPath(linked));
            Assert.Equal(guest.Id, (await db.ExternalLogins.AsNoTracking().SingleAsync()).UserId);
        });

    [Fact]
    public Task GoogleOnlyProfileRequiresFreshProofFromItsLinkedSubject() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await AuthenticationSqlTests.SeedAsync(db);
            var owner = await db.Users.SingleAsync(x => x.Username == "customer1");
            owner.PasswordHash = null;
            db.ExternalLogins.Add(new ExternalLogin
            {
                UserId = owner.Id, Provider = ExternalLoginProvider.Google, ProviderSubject = "SignUpSubject", CreatedAt = owner.CreatedAt
            });
            await db.SaveChangesAsync();
            using var provider = new FakeProvider();
            using var root = new AeroZoneWebApplicationFactory();
            using var host = AuthenticationSqlTests.Configure(root,
                await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true), configure: builder =>
                {
                    builder.UseSetting("Authentication:Google:Enabled", "true")
                        .UseSetting("Authentication:Google:ClientId", FakeProvider.ClientId)
                        .UseSetting("Authentication:Google:ClientSecret", "fixture-only-secret");
                    builder.ConfigureServices(services => services.Configure<OpenIdConnectOptions>("Google", options =>
                    {
                        options.Authority = FakeProvider.Issuer;
                        options.Backchannel = new HttpClient(provider, disposeHandler: false);
                        options.TokenValidationParameters.ValidIssuers = [FakeProvider.Issuer];
                    }));
                });
            using var client = AuthenticationSqlTests.NewClient(host);
            using var login = await CallbackAsync(client, await StartAsync(client), "signup");
            Assert.Equal("/portal/search", AuthenticationSqlTests.RedirectPath(login));
            const string path = "/account/profile";
            foreach (var mode in new[] { "stale", "missing-auth-time", "fresh", "signup" })
            {
                Assert.DoesNotContain("name=\"destination\"", await client.GetStringAsync(path));
                using var challenge = await AuthenticationSqlTests.PostAsync(client, path + "/contact/google",
                    await AuthenticationSqlTests.TokenAsync(client, path), []);
                var query = QueryHelpers.ParseQuery(Assert.IsType<Uri>(challenge.Headers.Location).Query);
                Assert.Contains("auth_time", query["claims"].ToString());
                using var callback = await CallbackAsync(client, query, mode);
                Assert.Equal(mode == "signup" ? path : "/account/login?googleError=1", AuthenticationSqlTests.RedirectPath(callback));
            }
            Assert.Contains("name=\"destination\"", await client.GetStringAsync(path));
            Assert.Empty(await db.VerificationChallenges.ToArrayAsync());
        });

    private static async Task<Dictionary<string, Microsoft.Extensions.Primitives.StringValues>> StartAsync(HttpClient http, bool remember = false)
    {
        using var challenge = await AuthenticationSqlTests.PostAsync(http, "/account/google",
            await AuthenticationSqlTests.TokenAsync(http), [new("rememberMe", remember.ToString())]);
        var uri = Assert.IsType<Uri>(challenge.Headers.Location);
        Assert.Equal(FakeProvider.Issuer, uri.GetLeftPart(UriPartial.Authority));
        var query = QueryHelpers.ParseQuery(uri.Query);
        Assert.Equal("code", query["response_type"].ToString());
        Assert.Equal("openid", query["scope"].ToString());
        Assert.Equal("S256", query["code_challenge_method"].ToString());
        Assert.Equal("https://localhost:18443/signin-google", query["redirect_uri"].ToString());
        return query;
    }

    [Fact]
    public Task GoogleOnlyBookingContactRequiresFreshProofForDraftAndTarget() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await AuthenticationSqlTests.SeedAsync(db);
            var user = await db.Users.SingleAsync(x => x.Username == "customer1");
            user.PasswordHash = null;
            db.ExternalLogins.Add(new ExternalLogin
            {
                UserId = user.Id, Provider = ExternalLoginProvider.Google, ProviderSubject = "SignUpSubject", CreatedAt = user.CreatedAt
            });
            await db.SaveChangesAsync();
            var court = await db.Courts.OrderBy(x => x.Id).FirstAsync();
            using var provider = new FakeProvider();
            var inbox = new BookingGoogleSmsSink();
            using var root = new AeroZoneWebApplicationFactory();
            using var host = AuthenticationSqlTests.Configure(root,
                await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true), configure: builder =>
                {
                    builder.UseSetting("Authentication:Google:Enabled", "true")
                        .UseSetting("Authentication:Google:ClientId", FakeProvider.ClientId)
                        .UseSetting("Authentication:Google:ClientSecret", "fixture-only-secret")
                        .UseSetting("Otp:Enabled", "true").UseSetting("Otp:ActiveKeyVersion", "test")
                        .UseSetting("Otp:HmacKeys:test", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
                    builder.ConfigureServices(services =>
                    {
                        services.AddSingleton<ISmsSender>(inbox);
                        services.Configure<OpenIdConnectOptions>("Google", options =>
                        {
                            options.Authority = FakeProvider.Issuer;
                            options.Backchannel = new HttpClient(provider, disposeHandler: false);
                            options.TokenValidationParameters.ValidIssuers = [FakeProvider.Issuer];
                        });
                    });
                });
            using var client = AuthenticationSqlTests.NewClient(host);
            using var login = await CallbackAsync(client, await StartAsync(client), "signup");
            Assert.Equal("/portal/search", AuthenticationSqlTests.RedirectPath(login));
            var token = await AuthenticationSqlTests.TokenAsync(client, "/portal/search");
            KeyValuePair<string, string>[] slot =
            [
                new("branchId", court.BranchId.ToString()), new("courtId", court.Id.ToString()),
                new("date", DateTime.UtcNow.AddDays(4).ToString("yyyy-MM-dd")), new("first", "8"), new("last", "9")
            ];
            using var quote = await AuthenticationSqlTests.PostAsync(client, "/portal/pricing/preview", token, slot);
            quote.EnsureSuccessStatusCode();
            var priced = await quote.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            using var draft = await AuthenticationSqlTests.PostAsync(client, "/portal/booking/draft", token,
                [.. slot, new("revision", priced.GetProperty("revision").GetString()!)]);
            draft.EnsureSuccessStatusCode();
            var data = await draft.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var path = data.GetProperty("url").GetString()!;
            var draftId = QueryHelpers.ParseQuery(new Uri(new Uri("https://localhost:18443"), path).Query)["draft"].ToString();
            KeyValuePair<string, string>[] form = [new("draft", draftId), new("name", "Google Customer"),
                new("phone", "0987654987"), new("updatePhone", "true")];
            using var noProof = await AuthenticationSqlTests.PostAsync(client, "/portal/booking/contact/send", token, form);
            Assert.Equal(0, inbox.Count);
            using var original = await AuthenticationSqlTests.PostAsync(client, "/portal/booking/contact/google", token, form);
            var originalState = QueryHelpers.ParseQuery(Assert.IsType<Uri>(original.Headers.Location).Query);
            using var replacement = await AuthenticationSqlTests.PostAsync(client, "/portal/booking/contact/google", token,
                [.. form.Where(x => x.Key != "phone"), new("phone", "0987654988")]);
            Assert.NotNull(replacement.Headers.Location);
            using var late = await CallbackAsync(client, originalState, "signup");
            Assert.Equal("/account/login?googleError=1", AuthenticationSqlTests.RedirectPath(late));
            foreach (var mode in new[] { "stale", "fresh", "signup" })
            {
                using var challenge = await AuthenticationSqlTests.PostAsync(client, "/portal/booking/contact/google", token, form);
                var query = QueryHelpers.ParseQuery(Assert.IsType<Uri>(challenge.Headers.Location).Query);
                using var callback = await CallbackAsync(client, query, mode);
                Assert.Equal(mode == "signup" ? path : "/account/login?googleError=1", AuthenticationSqlTests.RedirectPath(callback));
            }
            using var otherTarget = await AuthenticationSqlTests.PostAsync(client, "/portal/booking/contact/send", token,
                [.. form.Where(x => x.Key != "phone"), new("phone", "0987654988")]);
            Assert.Equal(0, inbox.Count);
            using var sent = await AuthenticationSqlTests.PostAsync(client, "/portal/booking/contact/send", token, form);
            sent.EnsureSuccessStatusCode();
            Assert.Equal(1, inbox.Count);
            var challengeRow = Assert.Single(await db.VerificationChallenges.AsNoTracking().ToArrayAsync());
            Assert.Equal(VerificationPurpose.ChangePhone, challengeRow.Purpose);
            Assert.Equal("0987654987", challengeRow.Destination);
            Assert.Null(challengeRow.ConsumedAt);
        });

    private sealed class BookingGoogleSmsSink : ISmsSender
    {
        internal int Count { get; private set; }
        public Task<DeliveryStatus> SendAsync(SmsMessage message, CancellationToken ct)
        {
            Count++;
            return Task.FromResult(DeliveryStatus.Accepted);
        }
    }

    private static Task<HttpResponseMessage> CallbackAsync(HttpClient client,
        Dictionary<string, Microsoft.Extensions.Primitives.StringValues> start, string mode)
    {
        var code = string.Join('~', mode, start["nonce"].ToString(), start["code_challenge"].ToString());
        return client.GetAsync(QueryHelpers.AddQueryString("/signin-google", new Dictionary<string, string?>
        {
            ["code"] = code,
            ["state"] = mode == "state" ? "invalid-state" : start["state"].ToString()
        }));
    }

    private sealed class FakeProvider : HttpMessageHandler
    {
        public const string Issuer = "https://fake-oidc.example.invalid";
        public const string ClientId = "aerozone-test-client";
        private readonly RSA signing = RSA.Create(2048);
        private readonly RSA wrong = RSA.Create(2048);
        public bool DiscoveryCalled { get; private set; }
        public bool KeysCalled { get; private set; }
        public int Exchanges { get; private set; }
        public Exception? Failure { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/.well-known/openid-configuration":
                    DiscoveryCalled = true;
                    return Json(new
                    {
                        issuer = Issuer, authorization_endpoint = Issuer + "/authorize",
                        token_endpoint = Issuer + "/token", jwks_uri = Issuer + "/keys",
                        response_types_supported = new[] { "code" }, subject_types_supported = new[] { "public" },
                        id_token_signing_alg_values_supported = new[] { "RS256" }
                    });
                case "/keys":
                    KeysCalled = true;
                    var parameters = signing.ExportParameters(false);
                    return Json(new { keys = new[] { new {
                        kty = "RSA", use = "sig", kid = "fixture", alg = "RS256",
                        n = Base64UrlEncoder.Encode(parameters.Modulus!), e = Base64UrlEncoder.Encode(parameters.Exponent!)
                    } } });
                case "/token":
                    Exchanges++;
                    var body = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                    var parts = body["code"].ToString().Split('~', 3);
                    Assert.Equal(parts[2], Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(body["code_verifier"].ToString()))));
                    var mode = parts[0];
                    var now = DateTime.UtcNow;
                    var subject = mode switch
                    {
                        "unlinked" => "UnknownSubject",
                        "signup" or "stale" or "missing-auth-time" => "SignUpSubject",
                        "fresh" => "FreshSubject",
                        _ => "LinkedSubject"
                    };
                    Claim[] claims = [
                         new Claim("sub", subject),
                         new Claim("nonce", mode == "nonce" ? "wrong-nonce" : parts[1]),
                         new Claim("email", mode == "signup" ? "signup-fixture@gmail.com" : "customer1@example.invalid"),
                         new Claim("email_verified", "true", ClaimValueTypes.Boolean), new Claim("role", "Admin"),
                         new Claim("auth_time", EpochTime.GetIntDate(mode == "stale" ? now.AddMinutes(-8) : now)
                             .ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
                         new Claim("iat", EpochTime.GetIntDate(now.AddMinutes(-11)).ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64)];
                    var token = new JwtSecurityToken(mode == "issuer" ? Issuer + "/wrong" : Issuer,
                        mode == "audience" ? "wrong-audience" : ClientId,
                        claims.Where(claim => mode != "missing-auth-time" || claim.Type != "auth_time"),
                        now.AddMinutes(-30), mode == "expired" ? now.AddMinutes(-10) : now.AddMinutes(5),
                        new SigningCredentials(new RsaSecurityKey(mode == "signature" ? wrong : signing) { KeyId = "fixture" }, SecurityAlgorithms.RsaSha256));
                    return Json(new { id_token = new JwtSecurityTokenHandler().WriteToken(token), access_token = "fixture-access", token_type = "Bearer", expires_in = 300 });
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                signing.Dispose();
                wrong.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
