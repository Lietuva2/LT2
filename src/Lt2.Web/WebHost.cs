using System.Globalization;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Auth;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Meta;
using Lt2.Api.Contracts.Parliament;
using Lt2.Appeals;
using Lt2.SharedKernel.Http;
using Lt2.Audit;
using Lt2.Hosting;
using Lt2.Identity;
using Lt2.Notifications;
using Lt2.Parliament;
using Lt2.Usage;
using Lt2.SharedKernel.Persistence;
using Lt2.Web.Client;
using Lt2.Web.Components;
using Lt2.Web.Components.Layout;
using Lt2.Web.Components.Members;
using Lt2.Web.Endpoints;
using Lt2.Web.Jobs;
using Lt2.Web.Security;
using Lt2.Web.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Localization;
using Npgsql;
using Serilog;

namespace Lt2.Web;

/// <summary>Composition of the web host: modules, security, API, Blazor and observability.</summary>
internal static class WebHost
{
    public static void AddLt2Web(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        configuration.AddKeyPerFile("/run/secrets", optional: true, reloadOnChange: false);

        builder.AddLt2Observability("lt2-web");

        var services = builder.Services;
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(ConnectionStrings.Build(configuration)).Build());

        // Modules.
        services.AddIdentityModule(configuration);
        services.AddNotificationsModule(configuration);
        services.AddAuditModule();
        services.AddParliamentModule();

        // Design 9.5: a GET's reads of a bill in the catalogue and of its planned date are shared by every module in the request.
        CatalogueOfRequest.Register(services);
        AgendaOfRequest.Register(services);

        // Design 8.11.4: the AI draft through the Claude API only when configured (provider and key); AddAiAssistant then
        // adds its host to the outbound allowlist of the web host's HTTP clients (design 6.4).
        services.AddOutboundAllowlist(configuration);
        services.AddAiAssistant(configuration);

        // Design 8.13: the bill's official texts for a moderator's AI draft, from e-seimas when ESeimas:BaseAddress is set
        // (its host then joins the allowlist the same way).
        services.AddParliamentBillTexts(configuration);
        services.AddParliamentProposalTexts(configuration); // design 8.33.3: "Parengti su DI" for a proposal

        // Design 8.30.5: paying pledges through Paysera, only when its project and client are configured; its API's host then
        // joins the allowlist the same way.
        services.AddPaysera(configuration);

        // Design 6.2: confirming one's identity with Smart-ID or Mobile-ID, only when the provider is configured (or a trial
        // site's invented one is); its host then joins the allowlist the same way.
        services.AddIdentityProvider(configuration);
        services.AddAppealsModule();
        services.AddUsageModule();
        services.AddUsageCounting();
        RequireKeyEncryptionOutsideDevelopment(builder);
        if (!SecurityTxt.IsValidContact(configuration["Site:SecurityContact"]))
        {
            throw new InvalidOperationException("Site:SecurityContact must be empty, a mailto: address or an https address.");
        }

        // Design 3, 6.3: the administrators' Hangfire dashboard over the worker's storage; no Hangfire server runs here.
        services.AddLt2JobsDashboard();

        // Security plumbing (design 6.4).
        services.AddLt2Security(configuration);

        // API.
        services.AddProblemDetails();
        services.AddOpenApi("v1");
        services.AddLocalization();
        services.AddLt2Validators();
        services.AddScoped<ErrorMapper>();
        services.AddSingleton<IpHasher>();
        services.AddPageLoad(configuration);
        services.AddVisitorCache(configuration);
        services.AddSingleton<EmailHealthCheck>();
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
            .AddCheck<EmailHealthCheck>(EmailHealthCheck.Name, tags: [EmailHealthCheck.Name]);

        // Blazor: static server rendering for public pages, Interactive WebAssembly for signed-in features.
        services.AddRazorComponents()
            .AddInteractiveWebAssemblyComponents()
            .AddAuthenticationStateSerialization();

        // Design 6.8, 9.5: the page's request-forgery token, left out of a visitor's public page (PageAntiforgeryStateProvider).
        PageAntiforgeryStateProvider.Register(services);
        services.AddCascadingAuthenticationState();
        services.AddHttpContextAccessor();
        services.AddScoped<Islands>();
        services.AddScoped<AuthReads>();
        services.AddScoped<AuthWrites>();
        services.AddServerApi<IAuthApi, ServerAuthApi>();
        services.AddScoped<MeReads>();
        services.AddScoped<MeWrites>();
        services.AddServerApi<IMeApi, ServerMeApi>();
        services.AddScoped<IdentityConfirmations>();
        services.AddServerApi<IIdentityConfirmationApi, ServerIdentityConfirmationApi>();
        services.AddScoped<MpReads>();
        services.AddServerApi<Lt2.Api.Contracts.Mps.IMpApi, ServerMpApi>();
        services.AddScoped<MpResponseReads>();
        services.AddServerApi<Lt2.Api.Contracts.Mps.IMpResponsesApi, ServerMpResponsesApi>();
        services.AddServerApi<Lt2.Api.Contracts.Mps.IMpResponseModerationApi, ServerMpResponseModerationApi>();
        services.AddScoped<CommentReads>();
        services.AddServerApi<Lt2.Api.Contracts.Comments.ICommentsApi, ServerCommentsApi>();
        services.AddServerApi<Lt2.Api.Contracts.Comments.ICommentModerationApi, ServerCommentModerationApi>();
        services.AddScoped<ParliamentReads>();
        services.AddServerApi<IMetaApi, ServerMetaApi>();
        services.AddServerApi<IParliamentApi, ServerParliamentApi>();
        services.AddScoped<ProposalReads>();
        services.AddServerApi<IProposalsApi, ServerProposalsApi>();
        services.AddScoped<VoteClassificationReads>();
        services.AddServerApi<IVoteModerationApi, ServerVoteModerationApi>();
        services.AddScoped<DebateReads>();
        services.AddServerApi<IDebateModerationApi, ServerDebateModerationApi>();
        services.AddScoped<AgendaEntryWrites>();
        services.AddServerApi<IAgendaEntryApi, ServerAgendaEntryApi>();
        services.AddScoped<CommitteeEntryWrites>();
        services.AddServerApi<ICommitteeEntryApi, ServerCommitteeEntryApi>();
        services.AddScoped<RecordOfRequest>();
        services.AddScoped<AppealsReads>();
        services.AddServerApi<IAppealsApi, ServerAppealsApi>();
        services.AddScoped<ModerationCountReads>();
        services.AddScoped<ModerationReads>();
        services.AddScoped<TagStaff>();
        services.AddServerApi<IModerationApi, ServerModerationApi>();
        services.AddScoped<OrganisationReads>();
        services.AddServerApi<Lt2.Api.Contracts.Organisations.IOrganisationsApi, ServerOrganisationsApi>();
        services.AddServerApi<Lt2.Api.Contracts.Organisations.IOrganisationModerationApi, ServerOrganisationModerationApi>();
        services.AddScoped<BillListReads>();
        services.AddScoped<FollowsOfRequest>();
        services.AddScoped<AgendaReads>();
        services.AddScoped<CommitteeRows>();
        services.AddServerApi<Lt2.Api.Contracts.Agenda.IAgendaApi, ServerAgendaApi>();
        services.AddScoped<FollowReads>();
        services.AddScoped<ActivityReads>();
        services.AddServerApi<Lt2.Api.Contracts.Follows.IFollowsApi, ServerFollowsApi>();
        services.AddServerApi<Lt2.Api.Contracts.Follows.INoticeFrequencyApi, ServerNoticeFrequencyApi>();
        services.AddServerApi<Lt2.Api.Contracts.Follows.INoticeStopApi, ServerNoticeStopApi>();
        services.AddScoped<PhoneNoticeReads>();
        services.AddScoped<PhoneNoticeOffer>();
        services.AddServerApi<Lt2.Api.Contracts.Follows.IPhoneNoticesApi, ServerPhoneNoticesApi>();

        // Design 8.25: public profiles, the page composed from Identity, Notifications and Appeals.
        services.AddScoped<MemberReads>();
        services.AddScoped<MyProfileForms>();
        services.AddServerApi<Lt2.Api.Contracts.Me.IProfilesApi, ServerProfilesApi>();
        services.AddScoped<MyBillsReads>();
        services.AddScoped<TakingSides>();
        services.AddServerApi<Lt2.Api.Contracts.Me.IMyBillsApi, ServerMyBillsApi>();
        services.AddServerApi<Lt2.Api.Contracts.Me.IMyNewsApi, ServerMyNewsApi>();
        services.AddSingleton<AnalyticsCopies>();
        services.AddScoped<AnalyticsReads>();
        services.AddScoped<MyAgreementReads>();
        services.AddServerApi<Lt2.Api.Contracts.Analytics.IAnalyticsApi, ServerAnalyticsApi>();
        services.AddScoped<FrontPageAgenda>();
        services.AddSingleton<FrontPageFreshness>();
        services.AddSingleton<FeedbackLimiter>();
        services.AddScoped<FeedbackReads>();
        services.AddServerApi<Lt2.Api.Contracts.Feedback.IFeedbackApi, ServerFeedbackApi>();
        services.AddScoped<PledgeReads>();
        services.AddServerApi<Lt2.Api.Contracts.Pledges.IPledgeApi, ServerPledgeApi>();
        services.AddScoped<AdminReads>();
        services.AddServerApi<IAdminApi, ServerAdminApi>();
        services.AddScoped<UsageReads>();
        services.AddServerApi<Lt2.Api.Contracts.Admin.IUsageApi, ServerUsageApi>();
        services.AddScoped<DigestReads>();
        services.AddServerApi<Lt2.Api.Contracts.Digests.IDigestsApi, ServerDigestsApi>();
        services.AddScoped<MpMailReads>();
        services.AddServerApi<Lt2.Api.Contracts.Digests.IMpMailApi, ServerMpMailApi>();
        services.AddScoped<MpSendingAdminReads>();
        services.AddServerApi<Lt2.Api.Contracts.Digests.IMpSendingAdminApi, ServerMpSendingAdminApi>();
        services.AddScoped<AlertReads>();
        services.AddServerApi<Lt2.Api.Contracts.Alerts.IAlertsApi, ServerAlertsApi>();
        services.AddScoped<Lt2.Web.Components.Parliament.Formats>();
        services.AddSingleton<Previews.VotePreviewImages>();
        services.AddSingleton<Previews.BillPreviewImages>();
        services.AddSingleton<Previews.ListPreviewImages>();
        services.AddLt2ClientComponents();
    }

    public static void UseLt2Web(this WebApplication app)
    {
        // Design 8.20.2: without the key of the known browsers' hashes no browser is known, and sign-in works as for a stranger.
        if (string.IsNullOrWhiteSpace(app.Configuration["Security:DeviceHashKey"]))
        {
            app.Logger.LogWarning("Security:DeviceHashKey is not set (deploy/secrets/device_hash_key): no browser is known to an account");
        }

        // Design 6.4: without the key of the proof of work's signatures the host signs with a key of its own, valid on this instance only.
        if (string.IsNullOrWhiteSpace(app.Configuration["Security:BotCheckKey"]))
        {
            app.Logger.LogWarning("Security:BotCheckKey is not set (deploy/secrets/bot_check_key): proof-of-work challenges are signed with a key of this instance only");
        }

        // Design 6.2: without the key of the persons' hashes nobody can be kept to one account, so confirming is not offered.
        if (string.IsNullOrWhiteSpace(app.Configuration["Security:PersonHashKey"]))
        {
            app.Logger.LogWarning("Security:PersonHashKey is not set (deploy/secrets/person_hash_key): confirming an identity is not offered");
        }

        TrustedProxy.UseTrustedForwardedHeaders(app);
        app.UseLt2SecurityHeaders();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        // API errors become problem details; page errors show the Lithuanian error page.
        app.UseWhen(IsApi, api => api.UseExceptionHandler());
        app.UseWhen(context => !IsApi(context), pages => pages.UseExceptionHandler("/klaida", createScopeForErrors: true));
        app.UseWhen(IsApi, api => api.UseStatusCodePages(ProblemStatusPages.WriteAsync));

        // An address no page answers gets the site's own "not found" page, with the layout and its notices. Not the Hangfire
        // dashboard: its script reads its own answers (a refused form is a bare 403, not a page).
        app.UseWhen(
            context => !IsApi(context) && !JobsDashboard.IsDashboard(context.Request.Path),
            pages => pages.UseStatusCodePagesWithReExecute("/nerasta", createScopeForStatusCodePages: true));

        // Routing after the status-code pages, so the re-executed "/nerasta" request is routed to its page.
        app.UseRouting();

        // The layout's invented-data notice, read before a page renders: an error or a re-executed status page renders in one
        // pass and cannot wait for it (Components/Layout/InventedDataNotice).
        app.UseInventedDataNotice();

        // Design 8.25.2 (owner, 2026-11-16): a member's page answers only at its current address; any other name part redirects.
        app.UseMemberAddresses();

        // Design 8.19.4: the path of an MP's link holds its token; every log line keeps the path without it (Lt2.Hosting's
        // SecretPaths, applied to all log events and to the traces).
        app.UseSerilogRequestLogging(options => options.GetLevel = RequestLogLevel);

        var lithuanian = new CultureInfo("lt-LT");
        app.UseRequestLocalization(new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(lithuanian),
            SupportedCultures = [lithuanian],
            SupportedUICultures = [lithuanian],
            RequestCultureProviders = [],
        });

        app.UseAuthentication();

        // Design 8.27: the site's own usage statistics, after authentication so a signed-in session counts its account. It
        // looks at a request only when it is answered; static files never reach it (they are answered by routing).
        app.UseUsageCounting();

        // Design 9.5: a signed-out visitor's public page may be answered from the visitors' copy, kept a few seconds; after
        // authentication (a session never uses it) and after usage counting (a page answered from it is still counted).
        app.UseOutputCache();

        // Design 8.22.2: a member who has not accepted the terms in force may write nothing but the exempt routes; before
        // authorization, so the refusal is the same whatever else the route requires.
        app.UseMiddleware<TermsGate>();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.UseAntiforgery();

        // Design 9.5: pages render a few at a time, each within its time, and the rest are answered 503 at once (PageLoad); a
        // page whose request ended (its client went away) stops at its next read and is answered 499 (RequestCancellation).
        app.UseRequestTimeouts();
        app.UsePageLoad();

        // Design 8.21: what a signed-in session's menu offers, read before its page renders (Services/SessionMenuRead).
        app.UseSessionMenu();

        // Static files (the WebAssembly runtime, styles, scripts, images) are answered by the routing step itself, before
        // authentication: a signed-in browser's dozens of parallel downloads must not each look up the session in the
        // database (design 9.5). They need no person; pages and the API still check the session on every request, so an
        // ended session stops working at once.
        app.MapStaticAssets().ShortCircuit();
        Previews.VotePreviewImages.Map(app);
        Previews.BillPreviewImages.Map(app);
        Previews.ListPreviewImages.Map(app);
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
        app.MapHealthChecks("/health/email", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(EmailHealthCheck.Name),
            ResponseWriter = EmailHealthCheck.WriteAsync,
        });
        app.MapOpenApi("/openapi/{documentName}.json");
        app.MapLt2Api();
        app.MapLt2JobsDashboard();
        SecurityTxt.Map(app);
        MapOldAppealAddresses(app);
        app.MapRazorComponents<App>()
            .AddInteractiveWebAssemblyRenderMode()
            .AddAdditionalAssemblies(typeof(ClientAssembly).Assembly)
            .WithRequestTimeout(PageLoad.Policy)
            .Add(AnswerHead);
    }

    /// <summary>
    /// Pages answer HEAD as they answer GET, headers only (the server sends no body for HEAD): link-preview fetchers and
    /// checkers ask with HEAD before they read a page (design 8.22.5), and a 405 makes Facebook give up on the preview.
    /// The last method metadata is the one routing uses.
    /// </summary>
    private static void AnswerHead(EndpointBuilder endpoint)
    {
        if (endpoint.Metadata.OfType<HttpMethodMetadata>().LastOrDefault() is { } methods
            && methods.HttpMethods.Contains(HttpMethods.Get, StringComparer.OrdinalIgnoreCase)
            && !methods.HttpMethods.Contains(HttpMethods.Head, StringComparer.OrdinalIgnoreCase))
        {
            endpoint.Metadata.Add(new HttpMethodMetadata([.. methods.HttpMethods, HttpMethods.Head], methods.AcceptCorsPreflight));
        }
    }

    /// <summary>
    /// Design 8.12.1: the bill and the record are one page. The old record addresses (in emails, summaries and bookmarks)
    /// redirect permanently: <c>/seimas/{number}/kreipimasis</c> to the bill's page, its history to
    /// <c>/seimas/{number}/istorija</c>, and the proposal form <c>/kreipimaisi/naujas</c> to the list. The list itself moved
    /// from <c>/kreipimaisi</c> to <c>/projektai</c> (design 8.12.5); its old address keeps the query.
    /// </summary>
    private static void MapOldAppealAddresses(IEndpointRouteBuilder app)
    {
        static string Bill(string number) => "/seimas/" + Uri.EscapeDataString(number);
        app.MapGet("/seimas/{number}/kreipimasis", (string number) => Results.Redirect(Bill(number), permanent: true)).ExcludeFromDescription();
        app.MapGet("/seimas/{number}/kreipimasis/istorija", (string number) => Results.Redirect(Bill(number) + "/istorija", permanent: true)).ExcludeFromDescription();
        app.MapGet("/kreipimaisi/naujas", () => Results.Redirect("/projektai", permanent: true)).ExcludeFromDescription();
        app.MapGet("/kreipimaisi", (HttpRequest request) => Results.Redirect("/projektai" + request.QueryString, permanent: true)).ExcludeFromDescription();
    }

    /// <summary>
    /// Serilog's levels (an exception or a server error is an error), except that a request its client gave up on is not: its
    /// reads stop with the request's cancellation (<see cref="RequestCancellation"/>), which is the intended end of it.
    /// </summary>
    internal static Serilog.Events.LogEventLevel RequestLogLevel(HttpContext context, double elapsed, Exception? exception) =>
        context.RequestAborted.IsCancellationRequested && exception is null or OperationCanceledException
            ? Serilog.Events.LogEventLevel.Information
            : exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError
                ? Serilog.Events.LogEventLevel.Error
                : Serilog.Events.LogEventLevel.Information;

    private static bool IsApi(HttpContext context) =>
        context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);

    private static void RequireKeyEncryptionOutsideDevelopment(WebApplicationBuilder builder)
    {
        var configured = !string.IsNullOrEmpty(builder.Configuration["DataProtection:KeyEncryptionKey"]);
        if (!configured && !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException(
                "DataProtection:KeyEncryptionKey must be supplied (as a secret file) outside development.");
        }
    }
}
