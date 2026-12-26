using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Agenda;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 9.5: pages render a few at a time; past the queue a page is answered 503 at once with <c>Retry-After</c> and a short
/// page, while the API and the health checks are not held back; a page that takes longer than its time is answered the same.
/// </summary>
public sealed class PageLoadTests(DatabaseFixture database) : ApiTest(database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_page_past_the_limit_is_answered_503_at_once_while_the_api_and_health_checks_still_answer()
    {
        var gate = new Gate();
        await using var factory = new LimitedFactory(Database, gate, concurrent: 1, queue: 0, timeoutSeconds: 300);
        using var visitor = factory.NewBrowser();

        // The agenda page holds the one turn until the gate opens.
        var held = visitor.Client.GetAsync("/darbotvarke", Ct);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        using (var refused = await visitor.Client.GetAsync("/seimo-nariai", Ct))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            refused.Headers.RetryAfter?.Delta.ShouldBe(TimeSpan.FromSeconds(5));
            refused.Headers.CacheControl?.NoStore.ShouldBeTrue();
            refused.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
            var body = await refused.Content.ReadAsStringAsync(Ct);
            body.ShouldContain("<h1>Svetainė šiuo metu užimta</h1>");
            body.ShouldNotContain("Puslapis nerastas");
        }

        using (var health = await visitor.Client.GetAsync("/health/live", Ct))
        {
            health.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var api = await visitor.Client.GetAsync(ApiRoutes.Auth.Antiforgery, Ct))
        {
            api.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        gate.Open.TrySetResult();
        using (var done = await held)
        {
            done.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // The turn is free again.
        using var after = await visitor.Client.GetAsync("/seimo-nariai", Ct);
        after.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_page_that_takes_longer_than_its_time_stops_reading_and_is_answered_503()
    {
        var gate = new Gate();
        await using var factory = new LimitedFactory(Database, gate, concurrent: 8, queue: 32, timeoutSeconds: 1);
        using var visitor = factory.NewBrowser();

        using var late = await visitor.Client.GetAsync("/darbotvarke", Ct);

        late.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        late.Headers.RetryAfter?.Delta.ShouldBe(TimeSpan.FromSeconds(5));
        (await late.Content.ReadAsStringAsync(Ct)).ShouldContain("<h1>Svetainė šiuo metu užimta</h1>");
        gate.Cancelled.ShouldBeTrue("the page's read was given the request's cancellation and stopped");
    }

    private sealed class Gate
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Open { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Cancelled { get; set; }
    }

    /// <summary>The agenda as the server reads it, after waiting at the gate (with the token the page's read was given).</summary>
    private sealed class GatedAgenda(IAgendaApi inner, Gate gate) : IAgendaApi
    {
        public async Task<ApiResult<AgendaResponse>> GetAgendaAsync(CancellationToken cancellationToken = default)
        {
            gate.Entered.TrySetResult();
            try
            {
                await gate.Open.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                gate.Cancelled = true;
                throw;
            }

            return await inner.GetAgendaAsync(cancellationToken);
        }
    }

    private sealed class LimitedFactory(DatabaseFixture database, Gate gate, int concurrent, int queue, int timeoutSeconds) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("PageLoad:ConcurrentRenders", concurrent.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("PageLoad:QueueLength", queue.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("PageLoad:TimeoutSeconds", timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.ConfigureTestServices(services => services.AddScoped<IAgendaApi>(provider => RequestCancellationProxy<IAgendaApi>.Wrap(
                new GatedAgenda(provider.GetRequiredService<ServerAgendaApi>(), gate),
                provider.GetRequiredService<IHttpContextAccessor>(),
                provider.GetRequiredService<SharedReads>())));
        }
    }
}
