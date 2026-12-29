using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Organisations;
using Lt2.Web.Client;
using Lt2.Web.Client.Organisations;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// "Moderuoti" on an organisation's statement on the bill's page (design 8.14.14; owner, 2026-12-29): in the statement's "⋯", as
/// on a member's argument, for a moderator only, with what applies to the statement in its state.
/// </summary>
public sealed class OrganisationPositionsModerationTests : BunitContext
{
    private const string Bill = "XVP-0412";
    private static readonly Guid Shown = Guid.Parse("0193a1b2-0000-7000-8000-0000000000a1");
    private static readonly Guid Waiting = Guid.Parse("0193a1b2-0000-7000-8000-0000000000a2");
    private static readonly OrganisationLabelResponse Label = new(null, null);

    private readonly ApiFake _organisations;
    private readonly ApiFake _moderation;

    public OrganisationPositionsModerationTests()
    {
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        _organisations = Add<IOrganisationsApi>();
        _moderation = Add<IOrganisationModerationApi>();
        Add<IAppealsApi>();
        Add<IModerationApi>();
        Add<IFollowsApi>();
        Add<IMyBillsApi>();
        Add<IProfilesApi>();
        Add<Lt2.Api.Contracts.Auth.IAuthApi>();
        CommentFakes.Add(Services);
        MeFakes.Add(Services);
        AddAuthorization().SetAuthorized("moderatorius@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));

        _organisations.On("GetOnBillAsync", OnBill(Shown));
        _organisations.On("GetMineOnBillAsync", ApiResult<IReadOnlyList<MyBillOrganisationResponse>>.Ok([]));
        _moderation.On("GetOnBillAsync", Queued(seen: false));
    }

    [Fact]
    public void A_moderator_gets_Moderuoti_on_a_statement_and_no_list_of_statements_to_moderate()
    {
        var page = RenderFor(moderator: true);

        var open = page.Find($"#moderate-statement-{Shown}");
        open.ClassList.ShouldContain("menu__item");
        page.FindAll($"#report-statement-{Shown}").ShouldBeEmpty("a moderator acts, and does not report");
        page.FindAll($"#moderation-statement-{Shown}").ShouldBeEmpty("nothing is open before it is pressed");
        page.Markup.ShouldNotContain("Laukiantis tekstas", Case.Sensitive, "a waiting statement is in the queue only");

        open.Click();

        var panel = page.Find($"#moderation-statement-{Shown}");
        panel.TextContent.ShouldContain("Klaidina.");
        page.Find($"#org-action-seen-{Shown}").ShouldNotBeNull();
        page.Find($"#org-action-hide-{Shown}").ShouldNotBeNull();
    }

    [Fact]
    public void Palikti_is_offered_only_on_a_statement_not_yet_seen_or_reported()
    {
        _moderation.On("GetOnBillAsync", Queued(seen: true));
        var page = RenderFor(moderator: true);

        page.Find($"#moderate-statement-{Shown}").Click();

        page.FindAll($"#org-action-seen-{Shown}").ShouldBeEmpty();
        page.Find($"#org-action-hide-{Shown}").ShouldNotBeNull();
    }

    [Fact]
    public void A_statement_hidden_from_its_menu_leaves_the_page_without_reloading()
    {
        var page = RenderFor(moderator: true);
        page.Find($"#moderate-statement-{Shown}").Click();
        page.Find($"#org-action-hide-{Shown}").Click();
        page.Find($"#org-statement-{Shown}").Input("Įžeidimas.");
        _moderation.On("HideStatementAsync", ApiResult.Ok());
        _organisations.On("GetOnBillAsync", OnBill());

        page.Find($"#org-action-form-{Shown}").Submit();

        page.WaitForAssertion(() => page.FindAll($"#statement-{Shown}").ShouldBeEmpty());
        _moderation.Calls.Count(c => c == "HideStatementAsync").ShouldBe(1);
    }

    [Fact]
    public void A_member_gets_Pranesti_and_the_moderators_answer_is_never_asked_for()
    {
        var page = RenderFor(moderator: false);

        page.Find($"#report-statement-{Shown}").ShouldNotBeNull();
        page.FindAll("[id^='moderate-']").ShouldBeEmpty();
        _moderation.Calls.Count.ShouldBe(0);
    }

    private IRenderedComponent<OrganisationPositions> RenderFor(bool moderator) =>
        Render<OrganisationPositions>(p => p.Add(c => c.Number, Bill).Add(c => c.Moderator, moderator));

    private ApiFake Add<T>()
        where T : class
    {
        var api = DispatchProxy.Create<T, ApiFake>();
        Services.AddSingleton(api);
        return (ApiFake)(object)api;
    }

    private static ApiResult<BillStatementsResponse> OnBill(params Guid[] ids) => ApiResult<BillStatementsResponse>.Ok(new BillStatementsResponse(Bill, true,
        [.. ids.Select(id => new BillStatementResponse(Guid.NewGuid(), "pavyzdys", "Pavyzdžio asociacija", Label,
            new StatementResponse(id, "for", "Pritariame.", null, null, null, null, DateTimeOffset.UnixEpoch, null, "published")))]));

    /// <summary>The moderators' answer: the shown statement, reported unless seen, and one that waits.</summary>
    private static ApiResult<IReadOnlyList<QueueStatementResponse>> Queued(bool seen) => ApiResult<IReadOnlyList<QueueStatementResponse>>.Ok(
    [
        Statement(Shown, "Pritariame.", "published", seen, seen ? [] : [new QueueReportResponse(Guid.NewGuid(), "other", "Klaidina.", DateTimeOffset.UnixEpoch)]),
        Statement(Waiting, "Laukiantis tekstas", "pending", false, []),
    ]);

    private static QueueStatementResponse Statement(Guid id, string text, string status, bool seen, IReadOnlyList<QueueReportResponse> reports) =>
        new(id, new BillRefResponse(Bill, "Gyventojų pajamų mokesčio įstatymo pataisa"), Guid.NewGuid(), "pavyzdys", "Pavyzdžio asociacija", Label, "for", text, null, null, status, seen, [], reports, DateTimeOffset.UnixEpoch);
}
