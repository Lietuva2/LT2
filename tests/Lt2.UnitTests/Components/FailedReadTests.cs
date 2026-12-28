using System.Reflection;
using Bunit;
using Bunit.TestDoubles;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Admin;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Auth;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Mps;
using Lt2.Api.Contracts.Organisations;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Lt2.Web.Client.Comments;
using Lt2.Web.Client.Components;
using Lt2.Web.Client.Mps;
using Lt2.Web.Client.Organisations;
using Lt2.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.16.7: a read that fails, lost on the network or answered by a failing service, takes the preloader away and says so in
/// the part's message; it is never taken for an answer (an empty list, a missing invitation, no right to the page).
/// </summary>
public sealed class FailedReadTests : BunitContext
{
    private readonly ApiFake _organisations;
    private readonly ApiFake _organisationModeration;
    private readonly ApiFake _profiles;
    private readonly ApiFake _responses;
    private readonly ApiFake _responseModeration;
    private readonly ApiFake _comments;
    private readonly ApiFake _moderation;
    private readonly ApiFake _admin;
    private readonly ApiFake _me;
    private readonly BunitAuthorizationContext _auth;

    public FailedReadTests()
    {
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        _organisations = Add<IOrganisationsApi>();
        _organisationModeration = Add<IOrganisationModerationApi>();
        _profiles = Add<IProfilesApi>();
        _responses = Add<IMpResponsesApi>();
        _responseModeration = Add<IMpResponseModerationApi>();
        _comments = Add<ICommentModerationApi>();
        _moderation = Add<IModerationApi>();
        _admin = Add<IAdminApi>();
        Add<IAuthApi>();
        Add<IIdentityConfirmationApi>();
        _me = MeFakes.Add(Services);
        _auth = AddAuthorization();
        _auth.SetAuthorized(MeFakes.Member.Email);
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    private ApiFake Add<T>()
        where T : class
    {
        var api = DispatchProxy.Create<T, ApiFake>();
        Services.AddSingleton(api);
        return (ApiFake)(object)api;
    }

    private string Text(string key) => Services.GetRequiredService<IStringLocalizer<AppealUi>>()[key];

    /// <summary>What the part says of a failure: a lost read's message, or the general one for an answer without a detail.</summary>
    private string Said(string failure) => Text(failure is "unreachable" or "timeout" ? "Error.Network" : "Error.Generic");

    private static Task<ApiResult<T>> Failed<T>(string failure) => failure switch
    {
        "unreachable" => ApiFake.Unreachable<T>(),
        "timeout" => ApiFake.TimedOut<T>(),
        _ => Task.FromResult(ApiResult<T>.Fail(new ApiProblem { Status = 503, Code = "http.503" })),
    };

    private void SaysOnly<T>(IRenderedComponent<T> part, string failure)
        where T : IComponent
    {
        part.WaitForAssertion(() => part.Find("[role=alert]").TextContent.Trim().ShouldBe(Said(failure)));
        part.FindAll("[role=alert]").Count.ShouldBe(1);
        part.FindAll(".preloader").ShouldBeEmpty();
        part.Markup.ShouldNotContain("Įkeliama…");
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("503")]
    public void A_moderators_list_that_could_not_be_read_says_so(string failure)
    {
        _profiles.OnTask("GetModerationAsync", Failed<IReadOnlyList<ProfileModerationResponse>>(failure));
        _responseModeration.OnTask("GetAsync", Failed<MpResponseModerationResponse>(failure));
        _comments.OnTask("GetAsync", Failed<CommentModerationResponse>(failure));
        _organisationModeration.OnTask("GetHiddenAsync", Failed<HiddenOrganisationsResponse>(failure));
        _organisationModeration.OnTask("GetQueueAsync", Failed<OrganisationModerationResponse>(failure));
        _moderation.OnTask("GetRestrictionsAsync", Failed<IReadOnlyList<RestrictionResponse>>(failure));

        SaysOnly(Render<ProfileModerationView>(), failure);
        SaysOnly(Render<ResponseModerationView>(), failure);
        SaysOnly(Render<CommentModerationView>(), failure);
        SaysOnly(Render<HiddenOrganisationsView>(), failure);
        SaysOnly(Render<OrganisationQueueView>(), failure);
        var restrictions = Render<RestrictionList>();
        SaysOnly(restrictions, failure);
        restrictions.Markup.ShouldNotContain(Text("Restrict.None"), customMessage: "not an empty list");
    }

    [Fact]
    public void A_moderators_list_with_nothing_in_it_says_that_and_no_error()
    {
        _profiles.On<IReadOnlyList<ProfileModerationResponse>>("GetModerationAsync", ApiResult<IReadOnlyList<ProfileModerationResponse>>.Ok([]));
        _responseModeration.On("GetAsync", ApiResult<MpResponseModerationResponse>.Ok(new([], [])));
        _comments.On("GetAsync", ApiResult<CommentModerationResponse>.Ok(new([], [])));
        _organisationModeration.On("GetHiddenAsync", ApiResult<HiddenOrganisationsResponse>.Ok(new([], [])));

        Empty(Render<ProfileModerationView>(), "Mod.Empty");
        Empty(Render<ResponseModerationView>(), "Mod.Empty");
        Empty(Render<CommentModerationView>(), "Comments.Queue.None");
        Empty(Render<HiddenOrganisationsView>(), "Hidden.None");

        void Empty<T>(IRenderedComponent<T> part, string key)
            where T : IComponent
        {
            part.Markup.ShouldContain(Text(key));
            part.FindAll("[role=alert]").ShouldBeEmpty();
            part.FindAll(".preloader").ShouldBeEmpty();
        }
    }

    [Fact]
    public void The_organisations_queue_is_refused_only_to_someone_who_may_not_see_it()
    {
        _organisationModeration.On("GetQueueAsync", ApiResult<OrganisationModerationResponse>.Fail(new ApiProblem { Status = 403, Code = "forbidden" }));

        Render<OrganisationQueueView>().Find("[role=alert]").TextContent.ShouldBe(Text("Mod.Refused"));
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("503")]
    public void A_linked_mp_is_not_told_the_page_is_not_theirs_when_it_could_not_be_read(string failure)
    {
        _responses.OnTask("GetMyBillsAsync", Failed<MpBillsResponse>(failure));

        var page = Render<MpBills>();

        SaysOnly(page, failure);
        page.FindAll("#mp-bills-refused").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(401, "auth.required")]
    [InlineData(403, "forbidden")]
    [InlineData(404, "mp.not-linked")]
    public void An_account_that_speaks_for_no_mp_is_told_whom_the_page_is_for(int status, string code)
    {
        _responses.On("GetMyBillsAsync", ApiResult<MpBillsResponse>.Fail(new ApiProblem { Status = status, Code = code }));

        var page = Render<MpBills>();

        page.Find("#mp-bills-refused").TextContent.ShouldBe(Text("MpBills.NotLinked"));
        page.FindAll("[role=alert]").Count.ShouldBe(1);
        page.FindAll(".preloader").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("503")]
    public void The_accounts_screen_does_not_refuse_an_administrator_it_could_not_read(string failure)
    {
        _me.OnTask("GetAsync", Failed<MeResponse>(failure));

        var page = Render<AccountsAdmin>();

        SaysOnly(page, failure);
        page.FindAll("#accounts-refused").ShouldBeEmpty();
    }

    private IRenderedComponent<OrganisationInvite> OpenInvitation(string address = "/organizacijos/kvietimas#ABCD-EFGH-JKMN")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        return Render<OrganisationInvite>();
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("503")]
    public void An_invitation_that_could_not_be_read_is_not_called_missing(string failure)
    {
        _organisations.OnTask("GetInviteAsync", Failed<InviteResponse>(failure));

        var page = OpenInvitation();

        SaysOnly(page, failure);
        page.FindAll("#invite-missing").ShouldBeEmpty();
        page.FindAll("#invite-code-lead").ShouldBeEmpty();
    }

    [Fact]
    public void An_invitation_that_does_not_exist_is_called_missing()
    {
        _organisations.On("GetInviteAsync", ApiResult<InviteResponse>.Fail(new ApiProblem { Status = 404, Code = "invite.not-found", Detail = "Nėra." }));

        var page = OpenInvitation();

        page.Find("#invite-missing").TextContent.ShouldBe(Text("Org.Invite.Missing"));
        page.FindAll("[role=alert]").Count.ShouldBe(1);
        page.FindAll(".preloader").ShouldBeEmpty();
    }

    /// <summary>Design 8.14.14: a visitor signs in or registers on the invitation's page; the invitation is asked for only by a member.</summary>
    [Fact]
    public void An_invitation_opened_by_a_visitor_asks_to_sign_in_there_and_does_not_read_it()
    {
        _auth.SetNotAuthorized();

        var page = OpenInvitation();

        page.Find("#invite-sign-in-lead").TextContent.ShouldBe(Text("Org.Invite.SignInFirst"));
        page.FindComponent<SignInFlow>().Instance.ReturnTo.ShouldBe("/organizacijos/kvietimas#ABCD-EFGH-JKMN");
        page.FindAll("#invite-missing").ShouldBeEmpty();
        _organisations.Calls.ShouldNotContain("GetInviteAsync");
        _me.Calls.ShouldNotContain("GetAsync", "a visitor has no account to read");
    }

    [Fact]
    public void An_invitation_opened_before_the_registration_is_finished_asks_to_finish_it_first()
    {
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(MeFakes.Member with { RegistrationComplete = false }));

        var page = OpenInvitation();

        page.FindAll("#invite-sign-in").Count.ShouldBe(1);
        _organisations.Calls.ShouldNotContain("GetInviteAsync");
    }

    [Fact]
    public void A_visitor_who_types_the_invitations_code_keeps_it_through_the_sign_in()
    {
        _auth.SetNotAuthorized();
        var page = OpenInvitation("/organizacijos/kvietimas");

        page.Find("input").Input("ABCD-EFGH-JKMN");
        page.Find("form").Submit();

        page.WaitForAssertion(() => page.FindComponent<SignInFlow>().Instance.ReturnTo.ShouldBe("/organizacijos/kvietimas#ABCD-EFGH-JKMN"));
        _organisations.Calls.ShouldNotContain("GetInviteAsync");
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("503")]
    public void A_typed_invitation_code_that_could_not_be_read_can_be_typed_again(string failure)
    {
        _organisations.OnEachTask("GetInviteAsync", Failed<InviteResponse>(failure), Task.FromResult(ApiResult<InviteResponse>.Ok(new("pavyzdine", "Pavyzdinė bendrija", true, false))));
        var page = OpenInvitation("/organizacijos/kvietimas");

        page.Find("input").Input("ABCD-EFGH-JKMN");
        page.Find("form").Submit();

        page.WaitForAssertion(() => page.Find("[role=alert]").TextContent.ShouldContain(Said(failure)));
        page.FindAll("#invite-missing").ShouldBeEmpty();
        page.Find("input").Input("ABCD-EFGH-JKMN");
        page.Find("form").Submit();
        page.WaitForAssertion(() => page.Find("#invite").TextContent.ShouldContain("Pavyzdinė bendrija"));
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("503")]
    public void The_address_in_use_that_could_not_be_read_says_so(string failure)
    {
        _me.OnTask("GetAsync", Failed<MeResponse>(failure));

        var part = Render<MyEmail>();

        SaysOnly(part, failure);
        part.FindAll("#email-current").ShouldBeEmpty();
    }

    private static readonly SessionResponse ThisSession = new() { Id = Guid.NewGuid(), Method = "pop", Device = "Ši naršyklė", IsCurrent = true };
    private static readonly SessionResponse OtherSession = new() { Id = Guid.NewGuid(), Method = "otp", Device = "Kitas telefonas" };
    private static readonly KnownBrowserResponse ThisBrowser = new(Guid.NewGuid(), "Žinoma čia", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, true);
    private static readonly KnownBrowserResponse OtherBrowser = new(Guid.NewGuid(), "Žinoma kitur", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, false);

    /// <summary>"Saugumas ir duomenys" with two sessions and two known browsers; each list's second read gets the given answer.</summary>
    private IRenderedComponent<AccountSecurity> OpenSecurity(string refresh)
    {
        _me.OnEachTask("GetSessionsAsync", Task.FromResult(ApiResult<IReadOnlyList<SessionResponse>>.Ok([ThisSession, OtherSession])), Failed<IReadOnlyList<SessionResponse>>(refresh));
        _me.OnEachTask("GetKnownBrowsersAsync", Task.FromResult(ApiResult<IReadOnlyList<KnownBrowserResponse>>.Ok([ThisBrowser, OtherBrowser])), Failed<IReadOnlyList<KnownBrowserResponse>>(refresh));
        return Render<AccountSecurity>();
    }

    private static AngleSharp.Dom.IElement ButtonOf(IRenderedComponent<AccountSecurity> page, string device) =>
        page.FindAll(".rows > li").Single(r => r.TextContent.Contains(device, StringComparison.Ordinal)).QuerySelector("button")!;

    private void SaysOf(IRenderedComponent<AccountSecurity> page, string failure) =>
        page.WaitForAssertion(() => page.FindAll("[role=alert]").Select(a => a.QuerySelector("p")?.TextContent).ShouldContain(Said(failure)));

    [Theory]
    [InlineData("unreachable")]
    [InlineData("timeout")]
    [InlineData("503")]
    public void An_ended_session_goes_from_the_list_though_the_list_could_not_be_read_again(string failure)
    {
        _me.On("EndSessionAsync", ApiResult.Ok());
        var page = OpenSecurity(failure);

        ButtonOf(page, OtherSession.Device!).Click();

        SaysOf(page, failure);
        page.Markup.ShouldNotContain(OtherSession.Device!, customMessage: "nothing to end twice");
        page.Markup.ShouldContain(ThisSession.Device!);
        page.Markup.ShouldContain(OtherBrowser.Device!);
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("timeout")]
    [InlineData("503")]
    public void A_forgotten_browser_goes_from_the_list_though_the_list_could_not_be_read_again(string failure)
    {
        _me.On("ForgetKnownBrowserAsync", ApiResult.Ok());
        var page = OpenSecurity(failure);

        ButtonOf(page, OtherBrowser.Device!).Click();

        SaysOf(page, failure);
        page.Find("#known-browser-list").TextContent.ShouldNotContain(OtherBrowser.Device!, customMessage: "nothing to forget twice");
        page.Find("#known-browser-list").TextContent.ShouldContain(ThisBrowser.Device!);
        page.Markup.ShouldContain(OtherSession.Device!);
    }

    [Fact]
    public void A_session_or_browser_the_server_did_not_remove_stays_in_its_list()
    {
        var refused = ApiResult.Fail(new ApiProblem { Status = 503, Code = "http.503" });
        _me.On("EndSessionAsync", refused);
        _me.On("ForgetKnownBrowserAsync", refused);
        var page = OpenSecurity("503");

        ButtonOf(page, OtherSession.Device!).Click();
        ButtonOf(page, OtherBrowser.Device!).Click();

        SaysOf(page, "503");
        ButtonOf(page, OtherSession.Device!).HasAttribute("disabled").ShouldBeFalse();
        ButtonOf(page, OtherBrowser.Device!).HasAttribute("disabled").ShouldBeFalse();
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("503")]
    public void A_lifted_restriction_goes_from_the_list_though_the_list_could_not_be_read_again(string failure)
    {
        var lifted = new RestrictionResponse(Guid.NewGuid(), "Tomas", null, "Priežastis.", DateTimeOffset.UnixEpoch, true, null, null);
        var held = lifted with { Id = Guid.NewGuid(), DisplayName = "Ona Jonaitienė" };
        _moderation.OnEachTask("GetRestrictionsAsync", Task.FromResult(ApiResult<IReadOnlyList<RestrictionResponse>>.Ok([lifted, held])), Failed<IReadOnlyList<RestrictionResponse>>(failure));
        _moderation.On("LiftRestrictionAsync", ApiResult.Ok());
        var list = Render<RestrictionList>();

        list.Find($"#lift-open-{lifted.Id}").Click();
        list.Find($"#lift-statement-{lifted.Id}").Change("Paaiškinimas.");
        list.Find($"#restriction-{lifted.Id} form").Submit();

        list.WaitForAssertion(() => list.Find("[role=alert] p").TextContent.ShouldBe(Said(failure)));
        list.FindAll($"#restriction-{lifted.Id}").ShouldBeEmpty();
        list.FindAll($"#restriction-{held.Id}").ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("503")]
    public void A_removed_representative_goes_from_the_list_though_the_list_could_not_be_read_again(string failure)
    {
        var me = new RepresentativeResponse(Guid.NewGuid(), "Rūta Mockutė", true, DateTimeOffset.UnixEpoch);
        var removed = new RepresentativeResponse(Guid.NewGuid(), "Tomas", false, DateTimeOffset.UnixEpoch);
        _organisations.OnEachTask("GetManagementAsync",
            Task.FromResult(ApiResult<OrganisationManagementResponse>.Ok(new(true, [me, removed], "confirm.no-website", null, [], null))), Failed<OrganisationManagementResponse>(failure));
        _organisations.On("RemoveRepresentativeAsync", ApiResult.Ok());
        _organisations.On("GetInvitationAsync", ApiResult<OrganisationInvitationResponse>.Fail(new ApiProblem { Status = 404, Code = "invitation.not-found" }));
        var part = Render<OrganisationManage>(p => p.Add(c => c.Slug, "pavyzdine-asociacija").Add(c => c.Status, OrganisationStatuses.Active));

        part.Find($"#remove-{removed.Id}").Click();
        part.Find($"#remove-ask-{removed.Id}").TextContent.ShouldStartWith("Tomas");
        _organisations.Calls.ShouldNotContain("RemoveRepresentativeAsync", "a press asks first");
        part.Find($"#remove-confirm-{removed.Id}").Click();

        part.WaitForAssertion(() => part.Find("[role=alert] p").TextContent.ShouldBe(Said(failure)));
        part.FindAll($"#representative-{removed.Id}").ShouldBeEmpty();
        part.FindAll($"#representative-{me.Id}").ShouldNotBeEmpty();
    }
}
