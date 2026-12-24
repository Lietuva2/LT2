using System.Net;
using Lt2.Api.Contracts.Me;
using Microsoft.AspNetCore.Hosting;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>Confirming an identity (design 6.2) as a browser does it, with the invented provider of a trial site.</summary>
public static class IdentitySteps
{
    private static readonly Lock Gate = new();
    private static SharedFactory<Lt2Factory>? _host;
    private static int _person = 1000;

    /// <summary>The run's one host with the invented provider, its memory cache emptied for the test.</summary>
    public static Lt2Factory Host(DatabaseFixture database)
    {
        lock (Gate)
        {
            _host ??= new SharedFactory<Lt2Factory>(() => new IdentityFactory(database));
        }

        return _host.Take();
    }

    /// <summary>An invented person no other test uses.</summary>
    public static string NextPerson() => Interlocked.Increment(ref _person).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Starts at the provider for <paramref name="purpose"/>; the attempt's state.</summary>
    public static async Task<string> StartIdentityAsync(this TestBrowser browser, string purpose = "confirm")
    {
        using var response = await browser.PostAsync(IdentityRoutes.Start, new IdentityStartRequest { Purpose = purpose });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var url = new Uri((await response.ReadAsync<IdentityStartResponse>()).Url);
        url.GetLeftPart(UriPartial.Path).ShouldBe(Lt2Factory.Origin + "/paskyra/tapatybe/bandymas");
        return Uri.UnescapeDataString(url.Query["?state=".Length..]);
    }

    public static Task<HttpResponseMessage> CompleteIdentityAsync(this TestBrowser browser, string state, string person) =>
        browser.PostAsync(IdentityRoutes.Complete, new IdentityCompleteRequest { State = state, Code = person });

    /// <summary>Confirms the account's person, a new one unless given; the person.</summary>
    public static async Task<string> ConfirmIdentityAsync(this TestBrowser browser, string? person = null)
    {
        person ??= NextPerson();
        using var response = await browser.CompleteIdentityAsync(await browser.StartIdentityAsync(), person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.ReadAsync<IdentityCompleteResponse>()).Purpose.ShouldBe("confirm");
        return person;
    }

    public static Task<IdentityConfirmationResponse> MyIdentityAsync(this TestBrowser browser) => browser.GetJsonAsync<IdentityConfirmationResponse>(IdentityRoutes.Mine);

    private sealed class IdentityFactory(DatabaseFixture database) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Demo:Allowed", "true");
            builder.UseSetting("Identity:InventedProvider", "true");
        }
    }
}
