using System.Reflection;
using Bunit;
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
        AddAuthorization().SetAuthorized(MeFakes.Member.Email);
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
    private string Said(string failure) => Text(failure == "unreachable" ? "Error.Network" : "Error.Generic");

    private static Task<ApiResult<T>> Failed<T>(string failure) => failure == "unreachable"
        ? ApiFake.Unreachable<T>()
        : Task.FromResult(ApiResult<T>.Fail(new ApiProblem { Status = 503, Code = "http.503" }));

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
}
