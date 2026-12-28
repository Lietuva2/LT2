using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Lt2.Web.Components;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Lt2.Web.Services;

/// <summary>
/// How many pages the web host renders at once and for how long (design 9.5); options of the host
/// (<c>appsettings.json</c> <c>PageLoad</c>), not runtime settings. Sized for the design's smallest VPS (2 vCPU): in the load
/// test of 2026-11-28 the web process, not PostgreSQL, was the limit, and at saturation it served about 46 pages/s with p50 in
/// the tens of milliseconds, about 0.15 s each on average, so some 7 pages were in progress at once (Little's law); more at
/// once only made each slower. Eight in progress keeps both CPUs busy while some renders wait on the database.
/// </summary>
internal sealed class PageLoadOptions
{
    public const string Section = "PageLoad";

    /// <summary>Pages rendered at once (8: four per CPU of the smallest VPS).</summary>
    public int ConcurrentRenders { get; set; } = 8;

    /// <summary>Pages waiting for one of those (32: under a second of work at the measured 46 pages/s); the next is answered 503.</summary>
    public int QueueLength { get; set; } = 32;

    /// <summary>The <c>Retry-After</c> of a 503 (5 s).</summary>
    public int RetryAfterSeconds { get; set; } = 5;

    /// <summary>
    /// The longest a page may take, its wait for a turn included (15 s: Npgsql's wait for a pooled connection; a page this
    /// slow has failed, and its visitor has most likely gone).
    /// </summary>
    public int TimeoutSeconds { get; set; } = 15;
}

/// <summary>
/// Load shedding for pages (design 9.5): at most <see cref="PageLoadOptions.ConcurrentRenders"/> Blazor pages render at once,
/// <see cref="PageLoadOptions.QueueLength"/> wait in order, and any more are answered at once 503 with <c>Retry-After</c> and
/// a short page; a page not done within <see cref="PageLoadOptions.TimeoutSeconds"/> is answered the same (ASP.NET Core's
/// request timeouts, <see cref="Policy"/>). Only pages: the API has its per-client limits (design 6.4) and is what a member's
/// open page calls for every action, so refusing it would break an action halfway; static files are answered before this
/// (design 9.5); the health checks, the link-preview images and the jobs dashboard are no page. A page whose request ended
/// (<see cref="RequestEndedException"/>, <see cref="RequestCancellation"/>) is answered 499 when its client went away.
/// </summary>
internal static class PageLoad
{
    /// <summary>The request-timeout policy of the pages.</summary>
    public const string Policy = "pages";

    public static IServiceCollection AddPageLoad(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(PageLoadOptions.Section).Get<PageLoadOptions>() ?? new PageLoadOptions();
        services.AddSingleton(Options.Create(options));
        services.AddSingleton(new PageLimiter(new ConcurrencyLimiter(new ConcurrencyLimiterOptions
        {
            PermitLimit = Math.Max(1, options.ConcurrentRenders),
            QueueLimit = Math.Max(0, options.QueueLength),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        })));
        services.AddRequestTimeouts(timeouts => timeouts.AddPolicy(Policy, new RequestTimeoutPolicy
        {
            Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds)),
            TimeoutStatusCode = StatusCodes.Status503ServiceUnavailable,
            WriteTimeoutResponse = WriteBusyAsync,
        }));
        return services;
    }

    /// <summary>The limit and the end of a page's request, right before the page renders.</summary>
    public static IApplicationBuilder UsePageLoad(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (!IsPage(context))
        {
            await next(context);
            return;
        }

        try
        {
            using var lease = await context.RequestServices.GetRequiredService<PageLimiter>().Limiter.AcquireAsync(1, context.RequestAborted);
            if (!lease.IsAcquired)
            {
                await WriteBusyAsync(context);
                return;
            }

            await next(context);
        }
        catch (Exception e) when (e is RequestEndedException or OperationCanceledException
            && context.RequestAborted.IsCancellationRequested && !context.Response.HasStarted)
        {
            if (TimedOut(context))
            {
                await WriteBusyAsync(context);
                return;
            }

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            DisableStatusPages(context);
        }
    });

    /// <summary>A Blazor page's endpoint (an <c>@page</c> component).</summary>
    public static bool IsPage(HttpContext context) => context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null;

    private static bool TimedOut(HttpContext context) =>
        context.Features.Get<IHttpRequestTimeoutFeature>() is { } timeout && timeout.RequestTimeoutToken.IsCancellationRequested;

    /// <summary>503 with <c>Retry-After</c> and a short page of its own (no layout: rendering one is what the host cannot do now).</summary>
    private static async Task WriteBusyAsync(HttpContext context)
    {
        var response = context.Response;
        if (response.HasStarted)
        {
            return;
        }

        var options = context.RequestServices.GetRequiredService<IOptions<PageLoadOptions>>().Value;
        var l = context.RequestServices.GetRequiredService<IStringLocalizer<PageText>>();
        response.Clear();
        response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        response.Headers.RetryAfter = Math.Max(1, options.RetryAfterSeconds).ToString(CultureInfo.InvariantCulture);
        await WriteShortPageAsync(context, l["Busy.Title"], l["Busy.Text"]);
    }

    /// <summary>
    /// A short page of its own, without the layout, for a page that is refused before it renders: the host is busy, or the client
    /// address has sent a page's form too often (<c>SecurityServices</c>). The status is the caller's.
    /// </summary>
    public static async Task WriteShortPageAsync(HttpContext context, string heading, string sentence)
    {
        ArgumentNullException.ThrowIfNull(context);
        var response = context.Response;
        DisableStatusPages(context);
        response.Headers.CacheControl = "no-store";
        response.ContentType = "text/html; charset=utf-8";
        var title = WebUtility.HtmlEncode(heading);
        var text = WebUtility.HtmlEncode(sentence);
        await response.WriteAsync(
            "<!DOCTYPE html><html lang=\"lt\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
            + $"<meta name=\"robots\" content=\"noindex\"><title>{title} · Lietuva 2.0</title></head><body><h1>{title}</h1><p>{text}</p></body></html>",
            CancellationToken.None);
    }

    private static void DisableStatusPages(HttpContext context)
    {
        if (context.Features.Get<IStatusCodePagesFeature>() is { } statusPages)
        {
            statusPages.Enabled = false;
        }
    }

    /// <summary>The one limiter of the host's pages.</summary>
    internal sealed record PageLimiter(ConcurrencyLimiter Limiter);
}
