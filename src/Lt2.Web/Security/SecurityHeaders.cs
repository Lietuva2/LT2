namespace Lt2.Web.Security;

/// <summary>
/// Response headers of design 6.4. The Content Security Policy allows Blazor WebAssembly
/// (<c>'wasm-unsafe-eval'</c>) and nothing inline: no inline scripts or styles, no third-party origins.
/// </summary>
internal static class SecurityHeaders
{
    public const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self' 'wasm-unsafe-eval'; " +
        "style-src 'self'; " +
        "img-src 'self' data:; " +
        "font-src 'self'; " +
        "connect-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        // A pay button posts here and is redirected to Paysera's payment page (design 8.30.5); a browser checks every
        // address of a form's redirects against form-action, so without Paysera the button would stay on the form.
        "form-action 'self' https://*.paysera.com; " +
        "frame-ancestors 'none'";

    /// <summary>
    /// The administrators' Hangfire dashboard (<see cref="Jobs.JobsDashboard"/>, design 6.3) and nothing else: the policy above
    /// with one relaxation, <c>style-src-attr 'unsafe-inline'</c>, because the dashboard's own markup colours a job's state
    /// with a <c>style</c> attribute; and without <c>'wasm-unsafe-eval'</c>, which it does not need. No inline script and no
    /// <c>&lt;style&gt;</c> element is allowed, and its scripts, styles and fonts are its own, served from this host.
    /// </summary>
    public const string JobsDashboardContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self'; " +
        "style-src-attr 'unsafe-inline'; " +
        "img-src 'self' data:; " +
        "font-src 'self'; " +
        "connect-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    public const string PermissionsPolicy =
        "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=(), " +
        "interest-cohort=(), browsing-topics=()";

    public static IApplicationBuilder UseLt2SecurityHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                // The dashboard runs under its own path base (Hangfire's pipeline moves its prefix there).
                var dashboard = Jobs.JobsDashboard.IsDashboard(context.Request.PathBase.Add(context.Request.Path));
                headers.ContentSecurityPolicy = dashboard ? JobsDashboardContentSecurityPolicy : ContentSecurityPolicy;
                headers["Permissions-Policy"] = PermissionsPolicy;
                headers["Referrer-Policy"] = "no-referrer";
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                // A server error is never kept by a browser or a proxy: the next try asks again.
                if (context.Response.StatusCode >= StatusCodes.Status500InternalServerError)
                {
                    headers.CacheControl = "no-store";
                }

                // Design 9.5: a font file's name changes with its content (fonts/fonts.css), so a browser keeps it for a year.
                if (context.Response.StatusCode < StatusCodes.Status400BadRequest
                    && context.Request.Path.StartsWithSegments("/fonts", StringComparison.OrdinalIgnoreCase, out var font)
                    && font.Value!.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase))
                {
                    headers.CacheControl = "public, max-age=31536000, immutable";
                }

                // API answers are not stored anywhere unless an endpoint has said it is public (the parliament
                // reads of design 7.4 set "public, max-age=60" with an ETag); personal answers never set it.
                if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrEmpty(headers.CacheControl))
                {
                    headers.CacheControl = "no-store";
                }

                // Design 6.8: a page answered to a signed-in session can hold the person's own side or invitation code,
                // so no browser or proxy keeps it. A visitor's page is the same for everyone and may be kept.
                if (context.User.Identity?.IsAuthenticated == true
                    && context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
                {
                    headers.CacheControl = "no-store";
                }

                // Design 8.19.4: an MP's link opens a page for that MP only: never indexed, never stored (no referrer is
                // sent from any page, above). A member's stop link the same (design 8.24.1).
                if (IsMpLinkPage(context.Request.Path) || IsStopLinkPage(context.Request.Path))
                {
                    headers["X-Robots-Tag"] = "noindex, nofollow";
                    headers.CacheControl = "no-store";
                }

                // The administrators' Hangfire dashboard (design 6.3): nothing of it is kept, its scripts and polls included,
                // and it is never indexed.
                if (dashboard)
                {
                    headers.CacheControl = "no-store";
                    headers["X-Robots-Tag"] = "noindex, nofollow";
                }

                // Design 8.22.5: the pages of one's own account, staff, signing in and the pages a one-time link opens are no
                // page to find or to preview: never indexed (they carry no link preview either).
                if (IsPrivatePage(context.Request.Path))
                {
                    headers["X-Robots-Tag"] = "noindex, nofollow";
                }

                // Design 8.22.5: the link preview's image is fetched by other sites (a preview shown by a messenger or a
                // social network), which the same-origin policy above would refuse it to.
                if (context.Request.Path.StartsWithSegments("/img", StringComparison.OrdinalIgnoreCase))
                {
                    headers["Cross-Origin-Resource-Policy"] = "cross-origin";
                }

                return Task.CompletedTask;
            });
            return next(context);
        });

    /// <summary>The pages an MP's link opens (design 8.19.4): the preferences, the extra recipient's confirmation and a copy's stop.</summary>
    public static bool IsMpLinkPage(PathString path) =>
        path.StartsWithSegments(Lt2.Api.Contracts.Digests.MpMailRoutes.PreferencesPage, StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments(Lt2.Api.Contracts.Digests.MpMailRoutes.CopiesPage, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The pages that are never indexed (design 8.22.5): the account screens, staff screens, signing in and accepting the terms,
    /// an MP's own pages and the pages a one-time link opens (an MP's take-over, an office member's and a representative's
    /// invitation), and registering an organisation.
    /// </summary>
    public static bool IsPrivatePage(PathString path) =>
        PrivatePages.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] PrivatePages =
    [
        "/paskyra", Lt2.Vocabulary.AccountScreens.Activity, "/moderavimas", "/administravimas", "/prisijungti", "/taisykles/sutikimas", "/seimo-narys",
        "/organizacijos/kvietimas", "/organizacijos/nauja",
    ];

    /// <summary>The page a member's stop link opens (design 8.24.1).</summary>
    public static bool IsStopLinkPage(PathString path) =>
        path.StartsWithSegments(Lt2.Api.Contracts.Follows.NoticeStopRoutes.Page, StringComparison.OrdinalIgnoreCase);
}
