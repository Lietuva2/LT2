using System.Collections.Concurrent;
using System.Net;
using Lt2.Api.Contracts.Me;
using Lt2.Identity.Application.Confirmation;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
    public static async Task<string> StartIdentityAsync(this TestBrowser browser, string purpose = "confirm", bool showName = false)
    {
        using var response = await browser.PostAsync(IdentityRoutes.Start, new IdentityStartRequest { Purpose = purpose, ShowName = showName });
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

    /// <summary>Confirms a new person with "Rodyti mano patvirtintą vardą" ticked or not; what the site answered of the name, and the person.</summary>
    public static async Task<(bool? NameConfirmed, string Person)> ConfirmWithNameAsync(this TestBrowser browser, bool showName = true)
    {
        var person = NextPerson();
        using var response = await browser.CompleteIdentityAsync(await browser.StartIdentityAsync(showName: showName), person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return ((await response.ReadAsync<IdentityCompleteResponse>()).NameConfirmed, person);
    }

    public static Task<IdentityConfirmationResponse> MyIdentityAsync(this TestBrowser browser) => browser.GetJsonAsync<IdentityConfirmationResponse>(IdentityRoutes.Mine);

    /// <summary>The provider's next answer about <paramref name="person"/> waits until it is released, as one that is slow to answer.</summary>
    public static SlowAnswer HoldAnswer(string person)
    {
        var answer = new SlowAnswer();
        SlowProvider.Held[person] = answer;
        return answer;
    }

    /// <summary>An answer of the provider that waits.</summary>
    public sealed class SlowAnswer
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes once the site has asked the provider.</summary>
        public Task Asked => _asked.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public void Release() => _released.TrySetResult();

        internal Task WaitAsync(CancellationToken cancellationToken)
        {
            _asked.TrySetResult();
            return _released.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
        }
    }

    /// <summary>The invented provider, slow about the people of <see cref="HoldAnswer"/>.</summary>
    private sealed class SlowProvider : IPersonProvider
    {
        public static readonly ConcurrentDictionary<string, SlowAnswer> Held = new();

        private readonly TrialPersonProvider _provider = new();

        public bool IsConfigured => true;

        public bool IsInvented => true;

        public Task<Result<Uri>> AddressAsync(PersonRequest request, CancellationToken cancellationToken) => _provider.AddressAsync(request, cancellationToken);

        public async Task<Result<ProvenPerson>> PersonAsync(PersonAnswer answer, CancellationToken cancellationToken)
        {
            if (Held.TryRemove(answer.Code, out var held))
            {
                await held.WaitAsync(cancellationToken);
            }

            return await _provider.PersonAsync(answer, cancellationToken);
        }
    }

    private sealed class IdentityFactory(DatabaseFixture database) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Demo:Allowed", "true");
            builder.UseSetting("Identity:InventedProvider", "true");
            builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IPersonProvider, SlowProvider>()));
        }
    }
}
