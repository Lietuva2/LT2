using Lt2.Api.Contracts;
using Lt2.Identity;
using Lt2.Web.Security;
using Microsoft.AspNetCore.OutputCaching;

namespace Lt2.Web.Services;

/// <summary>
/// The visitors' copy of the public pages (design 9.5): a signed-out visitor's page is the same for every visitor (no
/// session, no islands, no antiforgery token, nothing of a person), so the web host keeps the HTML of a public page for
/// <see cref="VisitorCacheOptions.Seconds"/> and answers other visitors from it (ASP.NET Core's output cache, in this
/// process's memory). Kept only for a GET or HEAD without the session cookie and without a signed-in user, of a page on
/// <see cref="Pages"/>, answered 200 as <c>text/html</c> with no <c>Set-Cookie</c> and nothing that forbids storing it, by a
/// request that did not end early; varied by the path (case kept), the whole query and whether Blazor's enhanced navigation
/// asked. A signed-in session never reads or fills it. A write through the API evicts what it changed at once
/// (<see cref="Eviction"/>); what the worker changes (imports, the summary and closing jobs) shows within the copy's seconds.
/// </summary>
internal static class VisitorCache
{
    /// <summary>Every kept page.</summary>
    public const string AllTag = "pages";

    /// <summary>The pages built from the front page's copy of the agenda (the start page and <c>/darbotvarke</c>).</summary>
    public const string FrontTag = "front";

    /// <summary>
    /// The public pages a visitor's copy may be kept of, by route. A page is added here only when it is the same for every
    /// visitor; nothing behind sign-in, no staff, MP, token or one-time-link page (<see cref="SecurityHeaders.IsPrivatePage"/>,
    /// checked again on every request), no form that issues an antiforgery token.
    /// </summary>
    public static readonly IReadOnlySet<string> Pages = new HashSet<string>(StringComparer.Ordinal)
    {
        "/", "/darbotvarke", "/projektai", "/projektai/uzdaryti", "/seimas/{Number}", "/seimas/{Number}/istorija",
        "/seimas/balsavimai", "/seimas/balsavimai/{Id:long}", "/seimo-nariai", "/p/{Slug}", "/p/{Slug}/balsavimai",
        "/frakcijos/{Slug}", "/komitetai/{Slug}", "/organizacijos", "/o/{Slug}", "/nariai/{Id}", "/statistika", "/suvestines",
        "/suvestines/{Date}", "/metodika", "/seimo-duomenys", "/taisykles", "/privatumas", "/moderavimo-taisykles",
        "/kontaktai",
    };

    /// <summary>The tag of a bill's pages (its page and its history).</summary>
    public static string BillTag(string number) => "bill:" + number.ToUpperInvariant();

    public static IServiceCollection AddVisitorCache(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(VisitorCacheOptions.Section).Get<VisitorCacheOptions>() ?? new VisitorCacheOptions();
        services.Configure<SharedReadsOptions>(configuration.GetSection(SharedReadsOptions.Section));
        services.AddSingleton<SharedReads>();
        services.AddOutputCache(cache =>
        {
            cache.UseCaseSensitivePaths = true;
            cache.AddBasePolicy(new VisitorPagePolicy(TimeSpan.FromSeconds(Math.Max(0, options.Seconds))));
        });
        return services;
    }

    /// <summary>Whether this request may be answered from, or fill, the visitors' copy.</summary>
    public static bool Applies(HttpContext context)
    {
        var request = context.Request;
        return (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            && !request.Cookies.ContainsKey(IdentityModule.SessionCookieName)
            && context.User.Identity?.IsAuthenticated != true
            && context.GetEndpoint() is RouteEndpoint { RoutePattern.RawText: { } route } && Pages.Contains(route)
            && !SecurityHeaders.IsPrivatePage(request.Path)
            && !SecurityHeaders.IsMpLinkPage(request.Path)
            && !SecurityHeaders.IsStopLinkPage(request.Path)
            && !request.Path.StartsWithSegments(ApiRoutes.Prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The visitors' copy of what is rendered now must not be kept (the front page's agenda copy is already out of date, so the
    /// page would show the old counts for the copy's whole life).
    /// </summary>
    public static void DoNotKeep(HttpContext? context)
    {
        if (context?.Features.Get<IOutputCacheFeature>() is { } feature)
        {
            feature.Context.AllowCacheStorage = false;
        }
    }

    private static readonly object ChangedBill = new();

    /// <summary>
    /// Whether a write succeeded; one that did changed only the bill it answers with, though its address does not name it
    /// ("Man svarbu", "Sutinku"), so it evicts that bill's pages and not every page.
    /// </summary>
    public static bool ChangedOnBill(HttpContext context, Lt2.SharedKernel.Result<string> write)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(write);
        if (write.IsSuccess)
        {
            context.Items[ChangedBill] = write.Value;
        }

        return write.IsSuccess;
    }

    /// <summary>Blazor's answer to its enhanced navigation: "allow", in small letters.</summary>
    private const string EnhancedNavigation = "blazor-enhanced-nav";

    private sealed class VisitorPagePolicy(TimeSpan lifetime) : IOutputCachePolicy
    {
        public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            var http = context.HttpContext;
            var applies = lifetime > TimeSpan.Zero && Applies(http);
            context.EnableOutputCaching = applies;
            context.AllowCacheLookup = applies;
            context.AllowCacheStorage = applies;
            context.AllowLocking = true;
            if (!applies)
            {
                return ValueTask.CompletedTask;
            }

            context.ResponseExpirationTimeSpan = lifetime;
            context.CacheVaryByRules.VaryByValues["query"] = http.Request.QueryString.Value ?? "";
            context.CacheVaryByRules.VaryByValues["enhanced"] =
                http.Request.Headers.Accept.ToString().Contains("blazor-enhanced-nav=on", StringComparison.OrdinalIgnoreCase) ? "1" : "0";
            context.Tags.Add(AllTag);
            if (http.GetRouteValue("Number") is string number && http.Request.Path.StartsWithSegments("/seimas", StringComparison.Ordinal))
            {
                context.Tags.Add(BillTag(number));
            }

            if (http.Request.Path == "/" || http.Request.Path.StartsWithSegments("/darbotvarke", StringComparison.Ordinal))
            {
                context.Tags.Add(FrontTag);
            }

            return ValueTask.CompletedTask;
        }

        /// <summary>
        /// The kept copy gives common header values back in the framework's own case, "Allow" for the "allow" Blazor wrote, and
        /// blazor.web.js compares it exactly: it then loaded the kept page anew, and Back to the page before it opened at its top.
        /// </summary>
        public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            var response = context.HttpContext.Response;
            response.OnStarting(() =>
            {
                if (response.Headers.ContainsKey(EnhancedNavigation))
                {
                    response.Headers[EnhancedNavigation] = "allow";
                }

                return Task.CompletedTask;
            });
            return ValueTask.CompletedTask;
        }

        public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            var http = context.HttpContext;
            var response = http.Response;
            var cacheControl = response.Headers.CacheControl.ToString();
            if (response.StatusCode != StatusCodes.Status200OK
                || response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) != true
                || response.Headers.SetCookie.Count > 0
                || cacheControl.Contains("no-store", StringComparison.OrdinalIgnoreCase)
                || cacheControl.Contains("no-cache", StringComparison.OrdinalIgnoreCase)
                || cacheControl.Contains("private", StringComparison.OrdinalIgnoreCase)
                || http.RequestAborted.IsCancellationRequested
                || http.User.Identity?.IsAuthenticated == true)
            {
                context.AllowCacheStorage = false;
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// On every <c>/api/v1</c> write that succeeds (any method but GET, HEAD and OPTIONS; sign-in and the bot check aside, which
    /// change no page), the visitors' copies it may have changed are evicted before the answer is sent: a write about one bill
    /// (its route names the bill, or its handler told it, <see cref="ChangedOnBill"/>: the marks, which come most often) evicts
    /// that bill's pages and the front page's; any other write (an argument's edit, a comment, a statement, a response, a
    /// moderator's action, a profile, an account) evicts every copy. The lists of bills and other pages that show the bill keep
    /// their copy for its seconds. The <see cref="SharedReads"/> end with them, the lists
    /// too: a member sees at once what they did. A write that changes nothing anyone else sees (<see cref="ChangesNoPage"/>)
    /// evicts nothing.
    /// </summary>
    internal sealed class Eviction(IOutputCacheStore store, SharedReads shared) : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(next);
            var http = context.HttpContext;
            var method = http.Request.Method;
            if (!(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
                && http.GetEndpoint()?.Metadata.GetMetadata<ChangesNoPage>() is null
                && !http.Request.Path.StartsWithSegments(ApiRoutes.Auth.Group, StringComparison.OrdinalIgnoreCase)
                && !http.Request.Path.StartsWithSegments(ApiRoutes.BotCheck.Group, StringComparison.OrdinalIgnoreCase))
            {
                http.Response.OnStarting(async () =>
                {
                    var bill = http.GetRouteValue("number") as string ?? http.Items[ChangedBill] as string;
                    var tags = bill is null ? new[] { AllTag } : [BillTag(bill), FrontTag];
                    if (http.Response.StatusCode < StatusCodes.Status400BadRequest)
                    {
                        // The reads first: a page rendered between the two is then built from fresh ones.
                        if (bill is null)
                        {
                            shared.EndAll();
                        }
                        else
                        {
                            shared.EndBill(bill);
                        }

                        foreach (var tag in tags)
                        {
                            await store.EvictByTagAsync(tag, CancellationToken.None);
                        }
                    }
                });
            }

            return await next(context);
        }
    }
}

/// <summary>
/// On an endpoint whose write changes nothing a public page shows (<c>.WithMetadata(ChangesNoPage.Instance)</c>): a member's own
/// "seen" mark, sent on every bill's page they open, would otherwise evict that bill's copy for everyone.
/// </summary>
internal sealed class ChangesNoPage
{
    public static readonly ChangesNoPage Instance = new();

    private ChangesNoPage()
    {
    }
}

/// <summary>The visitors' copy of the public pages (design 9.5): how long it is kept (10 s; 0 turns it off).</summary>
internal sealed class VisitorCacheOptions
{
    public const string Section = "VisitorCache";

    public int Seconds { get; set; } = 10;
}
