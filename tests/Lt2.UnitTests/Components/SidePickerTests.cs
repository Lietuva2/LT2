using System.Reflection;
using Bunit;
using Bunit.TestDoubles;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.7 and 8.12.1: the bill page's side buttons read like the front page's row. With
/// a side the chosen one carries a decorative check mark (the state is <c>aria-pressed</c>), and two quiet links offer what can
/// follow. The voting sheet round them (<see cref="BillSides"/>) and its repeat after the arguments show the bill's live numbers.
/// </summary>
public sealed class SidePickerTests : BunitContext
{
    private readonly ApiFake _appeals;
    private readonly ApiFake _me;
    private readonly ApiFake _follows;
    private readonly ApiFake _digests;

    public SidePickerTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        var appeals = DispatchProxy.Create<IAppealsApi, ApiFake>();
        _appeals = (ApiFake)(object)appeals;
        Services.AddSingleton(appeals);
        _me = MeFakes.Add(Services);
        Services.AddSingleton(DispatchProxy.Create<IMyBillsApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<IModerationApi, ApiFake>());
        var follows = DispatchProxy.Create<IFollowsApi, ApiFake>();
        _follows = (ApiFake)(object)follows;
        Services.AddSingleton(follows);
        Services.AddSingleton(DispatchProxy.Create<IProfilesApi, ApiFake>());
        var digests = DispatchProxy.Create<Lt2.Api.Contracts.Digests.IDigestsApi, ApiFake>();
        _digests = (ApiFake)(object)digests;
        Services.AddSingleton(digests);
        AddAuthorization().SetAuthorized("member@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    private const string Bill = "XVP-0412";

    private static ApiResult<MyBillRecordResponse> Mine(string? side, bool following = false) =>
        ApiResult<MyBillRecordResponse>.Ok(new MyBillRecordResponse(side, [], null, [], null, true) { Following = following });

    private static ThresholdResponse Threshold(int participants) => new(100, "default", null, participants, false, false);

    /// <summary>The voting sheet of an open bill nobody has taken a side on.</summary>
    private IRenderedComponent<BillSides> Sheet(ThresholdResponse threshold) => Render<BillSides>(p => p.Add(c => c.Number, Bill).Add(c => c.Status, "open")
        .Add(c => c.Counts, new SideCountsResponse(0, 0, 0, 0)).Add(c => c.Threshold, threshold));

    private static ApiResult<FollowingResponse> Following(bool following) => ApiResult<FollowingResponse>.Ok(new FollowingResponse(following));

    /// <summary>
    /// Owner, 2026-11-17: taking a side does not reload the page. The counts, the surge note (design 6.6), how far the threshold is,
    /// the pair after the arguments and the follow button (a first side follows the bill, design 8.11.2) read the bill's live answer in place.
    /// </summary>
    [Fact]
    public void A_first_side_shows_in_the_counts_the_threshold_and_the_follow_button_without_reloading_the_page()
    {
        _appeals.OnEach("GetMineAsync", Mine(null), Mine("for", following: true));
        _appeals.On("TakePositionAsync", ApiResult.Ok());
        _appeals.On("GetRecordAsync", ApiResult<BillRecordResponse>.Ok(new BillRecordResponse(
            Guid.NewGuid(), new BillRefResponse(Bill, "Gyventojų pajamų mokesčio įstatymo pataisa"), "open", "", null,
            new SideCountsResponse(1, 0, 0, 0), Threshold(1), [], Surge: new SurgeResponse(100, 24))));
        _follows.On("GetFollowingAsync", Following(false));

        var figures = Sheet(Threshold(0));
        var again = Render<BillSidesAgain>(p => p.Add(c => c.Number, Bill).Add(c => c.Counts, new SideCountsResponse(0, 0, 0, 0)));
        var follow = Render<FollowButton>(p => p.Add(c => c.Kind, "bill").Add(c => c.Key, Bill).Add(c => c.Followers, 2));
        figures.Find("#nobody-yet").ShouldNotBeNull();
        figures.FindAll("#surge-note").ShouldBeEmpty();

        figures.Find("#side-for").Click();

        figures.WaitForAssertion(() => figures.Find("#side-for").GetAttribute("aria-pressed").ShouldBe("true"));
        again.WaitForAssertion(() => again.Find("#again-side-for").GetAttribute("aria-pressed").ShouldBe("true"));
        again.Find(".side-counts__for").TextContent.ShouldBe("1");
        figures.Markup.ShouldNotContain("Jūs prašote", customMessage: "no line says how one voted or how to take it back");
        figures.Find("#side-for").GetAttribute("title").ShouldBe("Dar kartą spustelėję tą patį mygtuką atšauksite pasirinkimą.");
        figures.WaitForAssertion(() => figures.Find("#count-for").TextContent.ShouldBe("1"));
        figures.FindAll("#nobody-yet").ShouldBeEmpty();
        figures.Find("#surge-note").TextContent.ShouldStartWith("Per pastarąsias 24 val. sukurtoms paskyroms tenka 100 %");
        figures.Find("#threshold-to-go").TextContent.ShouldBe("Iki suvestinės Seimo nariams trūksta 99 dalyvių.");
        follow.WaitForAssertion(() => follow.Find("#follow-toggle-bill").GetAttribute("aria-pressed").ShouldBe("true"));
        follow.Find("#followers-count").TextContent.ShouldBe("Sekėjai: 3");
        _follows.Calls.ShouldBe(["GetFollowingAsync"], "after the side the person's own answer says the bill is followed");
        Services.GetRequiredService<BunitNavigationManager>().History.ShouldBeEmpty("the page is not reloaded");
    }

    /// <summary>
    /// The follow button asks only whether this bill is followed, and after a side it asks nothing of its own: the person's own
    /// answer, read again for the page's islands anyway, says it (changing or withdrawing a side unfollows nothing, design 8.11.2).
    /// </summary>
    [Fact]
    public void A_side_changed_on_a_followed_bill_does_not_ask_about_the_follow_again()
    {
        _appeals.OnEach("GetMineAsync", Mine("for", following: true), Mine("against", following: true));
        _appeals.On("TakePositionAsync", ApiResult.Ok());
        _appeals.On("GetRecordAsync", ApiResult<BillRecordResponse>.Ok(new BillRecordResponse(
            Guid.NewGuid(), new BillRefResponse(Bill, "Gyventojų pajamų mokesčio įstatymo pataisa"), "open", "", null,
            new SideCountsResponse(0, 1, 0, 0), Threshold(1), [])));
        _follows.On("GetFollowingAsync", Following(true));

        var follow = Render<FollowButton>(p => p.Add(c => c.Kind, "bill").Add(c => c.Key, Bill).Add(c => c.Followers, 2));
        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        follow.Find("#follow-toggle-bill").GetAttribute("aria-pressed").ShouldBe("true");

        picker.Find("#side-against").Click();

        picker.WaitForAssertion(() => picker.Find("#side-against").GetAttribute("aria-pressed").ShouldBe("true"));
        _follows.Calls.ShouldBe(["GetFollowingAsync"]);
        _follows.Arguments.Single().Take(2).ShouldBe(["bill", Bill]);
        follow.Find("#followers-count").TextContent.ShouldBe("Sekėjai: 2");
    }

    /// <summary>
    /// Design 8.12.2 (owner, 2026-11-18): once the threshold is reached the line says so, with what is true of
    /// the summaries: the next one's planned day (and, while sending is off, that it is not sent), the last one that went, or
    /// that the next day is not known; a closed record speaks in the past tense.
    /// </summary>
    [Fact]
    public void A_reached_threshold_says_so_with_the_next_summarys_day()
    {
        var reached = new ThresholdResponse(100, "default", null, 11080, true, false);
        var day = new DateOnly(2026, 11, 23);

        var planned = Render<ThresholdLine>(p => p.Add(c => c.Threshold, reached).Add(c => c.NextDay, day));
        planned.Find("#threshold-reached").TextContent.ShouldBe("Riba pasiekta – balsuoti prašo 11 080 dalyvių.");
        planned.Find("#threshold-summary").TextContent.ShouldBe("Suvestinė Seimo nariams planuojama 2026-11-23.");

        var trial = Render<ThresholdLine>(p => p.Add(c => c.Threshold, reached).Add(c => c.NextDay, day).Add(c => c.Trial, true));
        trial.Find("#threshold-summary").TextContent.ShouldBe("Suvestinė planuojama 2026-11-23; kol vyksta bandymas, Seimo nariams ji nesiunčiama.");

        var unknown = Render<ThresholdLine>(p => p.Add(c => c.Threshold, reached with { Participants = 101 }));
        unknown.Find("#threshold-reached").TextContent.ShouldBe("Riba pasiekta – balsuoti prašo 101 dalyvis.");
        unknown.Find("#threshold-summary").TextContent.ShouldBe("Kitos suvestinės Seimo nariams data dar nežinoma.");

        var went = Render<ThresholdLine>(p => p.Add(c => c.Threshold, reached with { Participants = 102 })
            .Add(c => c.LastDay, new DateOnly(2026, 11, 16)).Add(c => c.LastSent, true));
        went.Find("#threshold-reached").TextContent.ShouldBe("Riba pasiekta – balsuoti prašo 102 dalyviai.");
        went.Find("#threshold-summary").TextContent.ShouldBe("Suvestinė Seimo nariams išsiųsta 2026-11-16.");

        var closed = Render<ThresholdLine>(p => p.Add(c => c.Threshold, reached).Add(c => c.Closed, true)
            .Add(c => c.NextDay, day).Add(c => c.LastDay, new DateOnly(2026, 11, 16)));
        closed.Find("#threshold-reached").TextContent.ShouldBe("Riba pasiekta – balsuoti prašė 11 080 dalyvių.");
        closed.Find("#threshold-summary").TextContent.ShouldBe("Bandomoji suvestinė sudaryta 2026-11-16; Seimo nariams ji nesiųsta.");

        var under = Render<ThresholdLine>(p => p.Add(c => c.Threshold, Threshold(40)));
        under.Find("#threshold-to-go").TextContent.ShouldBe("Iki suvestinės Seimo nariams trūksta 60 dalyvių.");
        under.FindAll("#threshold-reached").ShouldBeEmpty();
    }

    /// <summary>
    /// Design 8.12.2 (owner, 2026-11-21): a bill that counts as reached only because it was in a summary really sent, its
    /// participants now under the threshold, says so in place of "Riba pasiekta"; at or over the threshold it says "Riba
    /// pasiekta" whether or not it was in a summary; a closed record speaks in the past tense.
    /// </summary>
    [Fact]
    public void A_bill_reached_only_through_a_sent_summary_says_it_was_in_a_summary_to_mps()
    {
        var summarised = new ThresholdResponse(100, "default", null, 40, Reached: true, EnteredSummaries: true);

        Render<ThresholdLine>(p => p.Add(c => c.Threshold, summarised)).Find("#threshold-reached").TextContent
            .ShouldBe("Projektas jau buvo suvestinėje Seimo nariams – balsuoti prašo 40 dalyvių.");
        Render<ThresholdLine>(p => p.Add(c => c.Threshold, summarised with { Participants = 1 })).Find("#threshold-reached").TextContent
            .ShouldBe("Projektas jau buvo suvestinėje Seimo nariams – balsuoti prašo 1 dalyvis.");
        Render<ThresholdLine>(p => p.Add(c => c.Threshold, summarised with { Participants = 2 }).Add(c => c.Closed, true))
            .Find("#threshold-reached").TextContent.ShouldBe("Projektas jau buvo suvestinėje Seimo nariams – balsuoti prašė 2 dalyviai.");
        Render<ThresholdLine>(p => p.Add(c => c.Threshold, summarised with { Participants = 100 })).Find("#threshold-reached").TextContent
            .ShouldBe("Riba pasiekta – balsuoti prašo 100 dalyvių.", "at its threshold, the threshold is what is true");
    }

    /// <summary>A threshold first reached by a side taken on the page asks the day of the next summary then (design 8.12.2).</summary>
    [Fact]
    public void A_threshold_reached_on_the_page_asks_the_next_summarys_day()
    {
        _appeals.OnEach("GetMineAsync", Mine(null), Mine("for"));
        _appeals.On("TakePositionAsync", ApiResult.Ok());
        _appeals.On("GetRecordAsync", ApiResult<BillRecordResponse>.Ok(new BillRecordResponse(
            Guid.NewGuid(), new BillRefResponse(Bill, "Gyventojų pajamų mokesčio įstatymo pataisa"), "open", "", null,
            new SideCountsResponse(100, 0, 0, 0), new ThresholdResponse(100, "default", null, 100, true, false), [])));
        _follows.OnEach("GetFollowingAsync", Following(false), Following(true));
        _digests.On("GetRecordNextDigestAsync", ApiResult<Lt2.Api.Contracts.Digests.RecordNextDigestResponse>.Ok(new(new DateOnly(2026, 11, 23))));

        var threshold = Sheet(Threshold(99));
        threshold.Find("#threshold-to-go").TextContent.ShouldBe("Iki suvestinės Seimo nariams trūksta 1 dalyvio.");
        _digests.Calls.ShouldBeEmpty("the day is the server's, given with the page");

        threshold.Find("#side-for").Click();

        threshold.WaitForAssertion(() => threshold.Find("#threshold-summary").TextContent.ShouldBe("Suvestinė Seimo nariams planuojama 2026-11-23."));
        threshold.Find("#threshold-reached").TextContent.ShouldBe("Riba pasiekta – balsuoti prašo 100 dalyvių.");
        threshold.FindAll("#threshold-to-go").ShouldBeEmpty();
    }

    [Fact]
    public void The_chosen_side_has_a_decorative_check_mark_and_the_other_none()
    {
        _appeals.On("GetMineAsync", Mine("against"));

        var picker = Render<SidePicker>(p => p.Add(c => c.Number, "XVP-0412"));

        picker.Find(".pair").ClassList.ShouldContain("sides");
        picker.Find("#side-against").GetAttribute("aria-pressed").ShouldBe("true");
        picker.Find("#side-against .sides__check").GetAttribute("aria-hidden").ShouldBe("true");
        picker.FindAll("#side-for .sides__check").ShouldBeEmpty();
        picker.Find("#side-for").HasAttribute("disabled").ShouldBeFalse("the other side is still a button that changes it");
    }

    /// <summary>
    /// Design 8.7, owner 2026-11-18: no "Atsiimti". The pressed button takes the side back, naming it (the server changes
    /// nothing if the person no longer has it); it is described by the line whose side it is, and its title says how to take
    /// it back (owner, 2026-11-19: the line under the buttons saying so went, after a press too; a later onboarding is to
    /// explain it). The second click of a double click does nothing, so a side just taken is not taken back by the same gesture.
    /// </summary>
    [Fact]
    public void Pressing_ones_own_side_again_takes_it_back_and_a_double_clicks_second_press_does_nothing()
    {
        _appeals.OnEach("GetMineAsync", Mine("for"), Mine(null));
        _appeals.On("ClearPositionAsync", ApiResult.Ok());
        _appeals.On("GetRecordAsync", ApiResult<BillRecordResponse>.Ok(new BillRecordResponse(
            Guid.NewGuid(), new BillRefResponse(Bill, "Gyventojų pajamų mokesčio įstatymo pataisa"), "open", "", null,
            new SideCountsResponse(0, 0, 0, 0), Threshold(0), [])));
        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));

        picker.Markup.ShouldNotContain("Atsiimti");
        picker.Markup.ShouldNotContain(">Paspaudę dar kartą", customMessage: "only the pressed button's title says it");
        picker.Find("#side-for").GetAttribute("title").ShouldBe("Dar kartą spustelėję tą patį mygtuką atšauksite pasirinkimą.");

        picker.Find("#side-for").Click(new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Detail = 2 });
        _appeals.Calls.ShouldNotContain("ClearPositionAsync");

        picker.Find("#side-for").Click();
        picker.WaitForAssertion(() => picker.Find("#side-for").GetAttribute("aria-pressed").ShouldBe("false"));
        ((PositionRequest)_appeals.Arguments[_appeals.Calls.IndexOf("ClearPositionAsync")][1]!).Side.ShouldBe("for");
        _appeals.Calls.ShouldNotContain("TakePositionAsync");
        picker.Find("#side-private").TextContent.ShouldBe("Jūsų pasirinkimas nėra viešas.");
        SidePresses.Ignored(0).ShouldBeFalse("a key press");
        SidePresses.Ignored(1).ShouldBeFalse();
        SidePresses.Ignored(2).ShouldBeTrue();
    }

    [Fact]
    public void Without_a_side_neither_has_a_check_mark()
    {
        _appeals.On("GetMineAsync", Mine(null));

        var picker = Render<SidePicker>(p => p.Add(c => c.Number, "XVP-0412"));

        picker.FindAll(".sides__check").ShouldBeEmpty();
        picker.FindAll(".sides button").Select(b => b.GetAttribute("aria-pressed")).ShouldBe(["false", "false"]);
    }

    /// <summary>
    /// Design 8.5.4 (owner, 2026-11-17): the MP's own account takes no side. Once the island runs the buttons give way to one
    /// line pointing to the MP's response; an office member keeps them.
    /// </summary>
    [Fact]
    public void The_mps_own_account_gets_one_line_to_the_response_in_place_of_the_sides()
    {
        _appeals.On("GetMineAsync", Mine(null));
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(MeFakes.MpAccount));

        var picker = Render<SidePicker>(p => p.Add(c => c.Number, "XVP-0412"));

        picker.FindAll("#side-for").ShouldBeEmpty();
        picker.FindAll("#side-against").ShouldBeEmpty();
        var line = picker.Find("#side-mp-account");
        line.QuerySelector("a")!.GetAttribute("href").ShouldBe("/seimas/XVP-0412#responses");
    }

    [Fact]
    public void An_office_member_takes_a_side_as_any_member()
    {
        _appeals.On("GetMineAsync", Mine(null));
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(MeFakes.Member with { Mp = MeFakes.MpAccount.Mp! with { Part = "office" } }));

        var picker = Render<SidePicker>(p => p.Add(c => c.Number, "XVP-0412"));

        picker.FindAll("#side-for").ShouldHaveSingleItem();
        picker.FindAll("#side-mp-account").ShouldBeEmpty();
    }
    /// <summary>
    /// One lost or timed-out read of the person's own answer, which the bill page's islands share: neither island awaiting it
    /// fails (the page's error bar), each stays as before the answer, and the next island to read asks again.
    /// </summary>
    [Theory]
    [InlineData("unreachable")]
    [InlineData("timed out")]
    public async Task One_failed_shared_read_fails_no_island_and_the_next_read_asks_again(string failure)
    {
        var read = new TaskCompletionSource<ApiResult<MyBillRecordResponse>>();
        _appeals.OnEachTask("GetMineAsync", read.Task, Task.FromResult(Mine("for")));
        var first = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        var second = Render<SidePicker>(p => p.Add(c => c.Number, Bill));

        await first.InvokeAsync(() => ApiFake.Fail(read, failure));

        foreach (var picker in new[] { first, second })
        {
            picker.WaitForAssertion(() => picker.Find("#side-for").GetAttribute("aria-pressed").ShouldBe("false"));
            picker.Find("#side-for").HasAttribute("disabled").ShouldBeTrue("no answer, no press");
        }

        _appeals.Calls.CountOf("GetMineAsync").ShouldBe(1, "both awaited the one read");

        var later = Render<SidePicker>(p => p.Add(c => c.Number, Bill));

        later.WaitForAssertion(() => later.Find("#side-for").GetAttribute("aria-pressed").ShouldBe("true"));
        _appeals.Calls.CountOf("GetMineAsync").ShouldBe(2, "the failed read was not kept");
    }

    /// <summary>
    /// Owner, 2026-12-28: a press before WebAssembly has started is not lost (js/lt2-early.js hands it over): the side is taken
    /// once the member's answer is read. A press that names the side one already has takes nothing back.
    /// </summary>
    [Theory]
    [InlineData(null, 1)]
    [InlineData("for", 0)]
    public void A_press_before_the_island_started_takes_the_side_and_never_takes_one_back(string? mine, int taken)
    {
        _appeals.OnEach("GetMineAsync", Mine(mine), Mine("for"));
        _appeals.On("TakePositionAsync", ApiResult.Ok());
        JSInterop.Setup<string?>("lt2Early.take", _ => true).SetResult("side-for");

        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));

        picker.WaitForAssertion(() => picker.Find("#side-for").GetAttribute("aria-pressed").ShouldBe("true"));
        _appeals.Calls.CountOf("TakePositionAsync").ShouldBe(taken);
        _appeals.Calls.ShouldNotContain("ClearPositionAsync");
        picker.Find(".sides__early").TextContent.ShouldBeEmpty();
    }

    /// <summary>
    /// Owner, 2026-12-28: once a side is taken two quiet links offer what can follow, in the pair after the arguments too. Inviting
    /// opens the link in place; writing asks the arguments' island for its form.
    /// </summary>
    [Fact]
    public void With_a_side_two_links_offer_an_argument_and_an_invitation()
    {
        _appeals.On("GetMineAsync", Mine("for"));
        _me.On("GetInvitationAsync", ApiResult<MyInvitationResponse>.Ok(new MyInvitationResponse("ABCD-EFGH", "/prisijungti#kodas=ABCD-EFGH", 0, true, null, true)));
        string? asked = null;
        Services.GetRequiredService<MyBillState>().WriteAsked += number => asked = number;

        var again = Render<SidePicker>(p => p.Add(c => c.Number, Bill).Add(c => c.IdPrefix, "again-").Add(c => c.Short, true));

        again.FindAll("#again-share-line").ShouldBeEmpty();
        again.Find("#again-side-invite").Click();
        again.WaitForElement("#again-share-link").GetAttribute("href").ShouldBe("/seimas/XVP-0412#kodas=ABCD-EFGH");
        again.Find("#again-side-invite").GetAttribute("aria-expanded").ShouldBe("true");
        again.Find("#again-side-write").Click();
        asked.ShouldBe(Bill);
    }

    [Fact]
    public void Without_a_side_there_is_nothing_to_follow_it_with()
    {
        _appeals.On("GetMineAsync", Mine(null));

        Render<SidePicker>(p => p.Add(c => c.Number, Bill)).FindAll(".side-next").ShouldBeEmpty();
    }

    /// <summary>The Seimas's latest stage result stands under the participants' numbers, not behind a switch (owner, 2026-12-28).</summary>
    [Fact]
    public void The_seimas_numbers_stand_under_the_participants()
    {
        _appeals.On("GetMineAsync", Mine(null));
        var sheet = Render<BillSides>(p => p.Add(c => c.Number, Bill).Add(c => c.Status, "open").Add(c => c.Counts, new SideCountsResponse(6800, 6800, 4280, 4280))
            .Add(c => c.Threshold, Threshold(40)).Add(c => c.Seimas, new SeimasVoteView(-60865, "Svarstymas", "2026 m. gegužės 19 d.", 74, 44, 10, true, false, null)));

        sheet.Find("#seimas-numbers .side-counts").TextContent.ShouldBe("74 už · 44 prieš · 10 susilaikė");
        sheet.Find("#seimas-vote-page").GetAttribute("href").ShouldBe("/seimas/balsavimai/-60865");
        sheet.FindAll("#side-numbers .splitbar").Count.ShouldBe(2);
    }

    /// <summary>The MP's own account takes no side (design 8.5.4): no second pair after the arguments.</summary>
    [Fact]
    public void The_mps_own_account_is_not_asked_again()
    {
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(MeFakes.MpAccount));

        Render<BillSidesAgain>(p => p.Add(c => c.Number, Bill).Add(c => c.Counts, new SideCountsResponse(1, 1, 0, 0))).Markup.Trim().ShouldBeEmpty();
    }
}
