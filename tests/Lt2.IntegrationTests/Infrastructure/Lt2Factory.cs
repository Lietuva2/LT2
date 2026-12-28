using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>The real web application over the test database, reached at <c>https://lt2.test</c>.</summary>
public class Lt2Factory(DatabaseFixture database, int codeRequestLimit = 100_000, int registrationLimit = 100_000) : WebApplicationFactory<Lt2.Web.Components.App>
{
    public const string Origin = "https://lt2.test";

    /// <summary>The client address every test request appears to come from (a documentation range, RFC 5737).</summary>
    public static readonly IPAddress ClientAddress = IPAddress.Parse("192.0.2.10");

    public DatabaseFixture Database { get; } = database;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Lt2", Database.AppConnectionString);
        builder.UseSetting("Security:IpHashKey", "test-ip-hash-key");

        // Design 8.20.2: the key of the known browsers' hashes, so a browser that signed in is known to the account.
        builder.UseSetting("Security:DeviceHashKey", "test-device-hash-key");
        builder.UseSetting("Security:PersonHashKey", "test-person-hash-key");
        builder.UseSetting("Security:BotCheckKey", "test-bot-check-key");
        builder.UseSetting("Moderation:ContactAddress", "moderatoriai@lt2.test");
        // No test calls a real AI provider, whatever the environment of the machine says (AGENTS.md); tests that need one put a fake in.
        builder.UseSetting("Ai:Provider", "");
        builder.UseSetting("Ai:ApiKey", "");
        // Nor a real Paysera project (design 8.30.5): PaymentTests puts in a stand-in.
        builder.UseSetting("Paysera:ClientId", "");
        builder.UseSetting("Paysera:ClientSecret", "");
        // The per-address limits are out of reach for the factory a whole run shares from one address: a limit the run could
        // reach would make a test pass or fail by how many requests the tests before it made. RateLimitTests checks them low on
        // factories of its own.
        builder.UseSetting("RateLimits:CodeRequest:PermitLimit", codeRequestLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("RateLimits:CodeRequest:WindowSeconds", "600");
        builder.UseSetting("RateLimits:Registration:PermitLimit", registrationLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("RateLimits:Registration:WindowSeconds", "600");
        builder.UseSetting("RateLimits:SignIn:PermitLimit", "100000");
        builder.UseSetting("RateLimits:SignIn:WindowSeconds", "600");
        builder.UseSetting("RateLimits:BotChallenge:PermitLimit", "100000");
        builder.UseSetting("RateLimits:BotChallenge:WindowSeconds", "600");

        // Design 8.19: the key of MP mail's hashes and links, and the MP link's limits high enough for a whole run from one
        // address (RateLimitTests checks them low on a factory of its own).
        builder.UseSetting("Security:MailHashKey", "test-mail-hash-key");

        // The test database's parliament is the stand-in's (synthetic), which locks MP mail (design 8.19.1) unless the mail is
        // declared caught: nothing here reaches a mailbox. MpSendingTests checks the lock on factories of its own.
        builder.UseSetting("Email:Caught", "true");
        builder.UseSetting("RateLimits:MpMail:PermitLimit", "100000");
        builder.UseSetting("RateLimits:OneTimeCode:PermitLimit", "100000");
        builder.UseSetting("RateLimits:MpMailToken:PermitLimit", "100000");
        // Design 9.5: a page's time limit far above what a page takes on a machine that also builds and runs other suites, so
        // no test fails by the machine's speed; PageLoadTests checks the limits low on factories of their own.
        builder.UseSetting("PageLoad:TimeoutSeconds", "300");
        // Design 9.5: the shared factory keeps no visitors' copy of a page, because tests change data under a page (by SQL too)
        // and read it again as a visitor within seconds; VisitorCacheTests checks the copy on a factory of its own. The same for
        // the shared reads of a member's page (SharedReadsTests).
        builder.UseSetting("VisitorCache:Seconds", "0");
        builder.UseSetting("SharedReads:Seconds", "0");
        // Design 9.4: nor /health/email's last answer (EmailHealthCheckTests).
        builder.UseSetting(Lt2.Web.Services.EmailHealthCheck.KeepSetting, "0");
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, ClientAddressStartupFilter>());
    }

    /// <summary>A new browser: its own cookies, sending this site's Origin like a real browser does.</summary>
    public TestBrowser NewBrowser()
    {
        // The browser's cookie jar is its own (as CreateClient's HandleCookies would make it), so the browser can tell when its
        // session changed and its antiforgery token with it.
        var cookies = new CookieContainer();
        var client = CreateDefaultClient(new Uri(Origin), new CookieContainerHandler(cookies));
        client.DefaultRequestHeaders.Add("Origin", Origin);
        return new TestBrowser(client, this, cookies);
    }

    /// <summary>
    /// The in-memory test server has no network connection, so it reports no client address. A real request always has
    /// one (Kestrel, or Caddy's forwarded header), and the audit log and rate limits depend on it.
    /// </summary>
    private sealed class ClientAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            var noted = 0;
            app.Use(async (context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress ??= ClientAddress;
                if (Interlocked.Exchange(ref noted, 1) == 0)
                {
                    RouteCoverage.NoteMapped(context.RequestServices.GetRequiredService<EndpointDataSource>());
                }

                await nextMiddleware(context);
                RouteCoverage.NoteReached(context);
            });
            next(app);
        };
    }
}
