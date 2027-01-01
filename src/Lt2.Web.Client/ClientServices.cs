using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client.Api;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lt2.Web.Client;

/// <summary>Marker for the client assembly, used by the server router.</summary>
public sealed class ClientAssembly;

public static class ClientServices
{
    /// <summary>The browser implementations of the typed API clients: plain HTTP calls to <c>/api/v1</c>.</summary>
    public static IServiceCollection AddLt2HttpApiClients(this IServiceCollection services, Uri baseAddress)
    {
        services.AddSingleton<AntiforgeryTokenCache>();
        // One HttpClient for the page, built here rather than by IHttpClientFactory: in the browser every request is a
        // fetch call, so there are no connections for a factory to pool or renew, and the factory's package is not worth
        // its download for one handler.
        services.AddSingleton(sp => new ApiHttp(new HttpClient(
            new AntiforgeryHandler(sp.GetRequiredService<AntiforgeryTokenCache>()) { InnerHandler = new HttpClientHandler() })
        {
            BaseAddress = baseAddress,
        }));
        services.AddScoped<IAuthApi, HttpAuthApi>();
        services.AddScoped<IMeApi, HttpMeApi>();
        services.AddScoped<IIdentityConfirmationApi, HttpIdentityConfirmationApi>();
        services.AddScoped<Lt2.Api.Contracts.Mps.IMpApi, HttpMpApi>();
        services.AddScoped<Lt2.Api.Contracts.Mps.IMpResponsesApi, HttpMpResponsesApi>();
        services.AddScoped<Lt2.Api.Contracts.Mps.IMpResponseModerationApi, HttpMpResponseModerationApi>();
        services.AddScoped<Lt2.Api.Contracts.Comments.ICommentsApi, HttpCommentsApi>();
        services.AddScoped<Lt2.Api.Contracts.Parliament.IParliamentApi, HttpParliamentApi>();
        services.AddScoped<Lt2.Api.Contracts.Parliament.IProposalsApi, HttpProposalsApi>();
        services.AddScoped<Lt2.Api.Contracts.Parliament.IVoteModerationApi, HttpVoteModerationApi>();
        services.AddScoped<Lt2.Api.Contracts.Parliament.IDebateModerationApi, HttpDebateModerationApi>();
        services.AddScoped<Lt2.Api.Contracts.Parliament.IAgendaEntryApi, HttpAgendaEntryApi>();
        services.AddScoped<Lt2.Api.Contracts.Parliament.ICommitteeEntryApi, HttpCommitteeEntryApi>();
        services.AddScoped<Lt2.Api.Contracts.Comments.ICommentModerationApi, HttpCommentModerationApi>();
        services.AddScoped<IMyBillsApi, HttpMyBillsApi>();
        services.AddScoped<IMyNewsApi, HttpMyNewsApi>();
        services.AddScoped<Lt2.Api.Contracts.Analytics.IAnalyticsApi, HttpAnalyticsApi>();
        services.AddSingleton<Lt2.Api.Contracts.Appeals.IAppealsApi, HttpAppealsApi>();
        services.AddSingleton<Lt2.Api.Contracts.Appeals.IModerationApi, HttpModerationApi>();
        services.AddScoped<Lt2.Api.Contracts.Follows.IFollowsApi, HttpFollowsApi>();
        services.AddScoped<Lt2.Api.Contracts.Me.IProfilesApi, HttpProfilesApi>();
        services.AddScoped<Lt2.Api.Contracts.Follows.INoticeFrequencyApi, HttpNoticeFrequencyApi>();
        services.AddScoped<Lt2.Api.Contracts.Follows.IPhoneNoticesApi, HttpPhoneNoticesApi>();
        services.AddScoped<Lt2.Api.Contracts.Follows.INoticeStopApi, HttpNoticeStopApi>();
        services.AddScoped<Lt2.Api.Contracts.Feedback.IFeedbackApi, HttpFeedbackApi>();
        services.AddScoped<Lt2.Api.Contracts.Pledges.IPledgeApi, HttpPledgeApi>();
        services.AddScoped<Lt2.Api.Contracts.Appeals.IAdminApi, HttpAdminApi>();
        services.AddScoped<Lt2.Api.Contracts.Admin.IUsageApi, HttpUsageApi>();
        services.AddScoped<Lt2.Api.Contracts.Digests.IDigestsApi, HttpDigestsApi>();
        services.AddScoped<Lt2.Api.Contracts.Digests.IMpMailApi, HttpMpMailApi>();
        services.AddScoped<Lt2.Api.Contracts.Digests.IMpSendingAdminApi, HttpMpSendingAdminApi>();
        services.AddScoped<Lt2.Api.Contracts.Alerts.IAlertsApi, HttpAlertsApi>();
        services.AddScoped<Lt2.Api.Contracts.Organisations.IOrganisationsApi, HttpOrganisationsApi>();
        services.AddScoped<Lt2.Api.Contracts.Organisations.IOrganisationModerationApi, HttpOrganisationModerationApi>();
        services.AddLt2Validators();
        services.AddScoped<Components.IPageAccount, Components.BrowserPageAccount>();

        // What the server carried into the page is set on the instance the browser's root provider gives, while the islands
        // take theirs from a scope: a scoped state would be two, and the islands would ask again for what the page brought.
        // So the state and all it is built from are one for the tab.
        services.AddSingleton<Components.PageScope>();
        services.AddSingleton<Appeals.MyBillState>();
        services.AddLt2ClientComponents();
        return services;
    }

    /// <summary>Services the interactive components need wherever they render (in the browser or prerendered).</summary>
    public static IServiceCollection AddLt2ClientComponents(this IServiceCollection services)
    {
        services.TryAddScoped<Components.PageScope>();
        services.AddScoped<Passkeys>();
        services.AddScoped<BotCheckBrowser>();
        services.AddScoped<PhoneBrowser>();
        services.TryAddScoped<Appeals.MyBillState>();

        // The person's own answer on a bill, read while the server prerenders the page, is carried into the page once for
        // all its islands (MyBillState.CarriedMine), on the server and in the browser alike.
        Microsoft.AspNetCore.Components.Infrastructure.RegisterPersistentComponentStateServiceCollectionExtensions
            .AddPersistentServiceRegistration<Appeals.MyBillState>(services, Microsoft.AspNetCore.Components.Web.RenderMode.InteractiveWebAssembly);
        services.AddScoped<Appeals.MyProposalState>();
        services.AddScoped<Agenda.MyAgendaState>();
        services.AddScoped<Appeals.SideWrites>();
        services.AddScoped<Appeals.ModerationDrafts>();
        services.AddScoped<Comments.CommentState>();
        services.TryAddScoped<Components.IPageAccount, Components.NoPageAccount>();
        services.AddScoped<Components.MyAccountState>();
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }
}
