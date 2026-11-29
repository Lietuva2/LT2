using System.Net;
using Lt2.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 9.5: a server-rendered page reads with its request's cancellation, so a page whose visitor has gone stops at its
/// next read, and that end is not logged as an error.
/// </summary>
public sealed class PageCancellationTests(DatabaseFixture database) : ApiTest(database)
{
    private const string AbortedHeader = "X-Test-Aborted";

    [Fact]
    public async Task A_page_whose_request_was_given_up_stops_reading_and_logs_no_error()
    {
        var sink = new LevelSink();
        await using var factory = new AbortingFactory(Database, sink);
        using var browser = factory.NewBrowser();

        // The same page, not given up: it renders.
        using (var whole = await browser.Client.GetAsync("/seimas/XVP-0412", TestContext.Current.CancellationToken))
        {
            whole.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        sink.Clear();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/seimas/XVP-0412");
        request.Headers.Add(AbortedHeader, "1");
        using var aborted = await browser.Client.SendAsync(request, TestContext.Current.CancellationToken);

        // ASP.NET Core's answer to a request its client gave up on: 499, no error page.
        ((int)aborted.StatusCode).ShouldBe(StatusCodes.Status499ClientClosedRequest);
        sink.Errors.ShouldBeEmpty();
    }

    /// <summary>The web application where a request carrying <see cref="AbortedHeader"/> arrives already given up by its client.</summary>
    private sealed class AbortingFactory(DatabaseFixture database, LevelSink sink) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<ILogEventSink>(sink);
                services.AddSingleton<IStartupFilter, AbortFilter>();
            });
        }
    }

    private sealed class AbortFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (context.Request.Headers.ContainsKey(AbortedHeader))
                {
                    context.RequestAborted = new CancellationToken(canceled: true);
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class LevelSink : ILogEventSink
    {
        private readonly List<string> _errors = [];

        public List<string> Errors
        {
            get
            {
                lock (_errors)
                {
                    return [.. _errors];
                }
            }
        }

        public void Clear()
        {
            lock (_errors)
            {
                _errors.Clear();
            }
        }

        public void Emit(LogEvent logEvent)
        {
            if (logEvent.Level >= LogEventLevel.Error)
            {
                lock (_errors)
                {
                    _errors.Add(logEvent.RenderMessage(System.Globalization.CultureInfo.InvariantCulture) + " " + logEvent.Exception);
                }
            }
        }
    }
}
