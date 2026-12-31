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
/// follow. The voting sheet round them (<see cref="BillSides"/>) and its repeat by the arguments show the bill's live numbers.
/// </summary>
public sealed class SidePickerTests : BunitContext
{
    private readonly ApiFake _appeals;
    private readonly ApiFake _me;
    private readonly ApiFake _follows;
    private readonly ApiFake _digests;
    private readonly ApiFake _identity;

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
        var identity = DispatchProxy.Create<IIdentityConfirmationApi, ApiFake>();
        _identity = (ApiFake)(object)identity;
        Services.AddSingleton(identity);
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
    /// the pair by the arguments and the follow button (a first side follows the bill, design 8.11.2) read the bill's live answer in place.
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
            .Add(c => c.LastDay, new DateOnly(2026, 11, 16)).Add(c => c.LastSent, true).Add(c => c.LastHref, "/suvestines/2026-11-16?projektas=XVP-0412"));
        went.Find("#threshold-reached").TextContent.ShouldBe("Riba pasiekta – balsuoti prašo 102 dalyviai.");
        went.Find("#threshold-summary").TextContent.ShouldBe("Suvestinė Seimo nariams išsiųsta 2026-11-16.");
        // The last one that went opens at this bill (owner, 2026-12-29); a planned one has no page yet.
        went.Find("#threshold-summary a").GetAttribute("href").ShouldBe("/suvestines/2026-11-16?projektas=XVP-0412");
        planned.FindAll("#threshold-summary a").ShouldBeEmpty();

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
        JSInterop.Invocations.ShouldNotContain(i => i.Identifier == "lt2Install.offer", "design 8.34.3: only a side taken offers to install the site");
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
        picker.WaitForAssertion(() => JSInterop.Invocations.Count(i => i.Identifier == "lt2Install.offer").ShouldBe(taken, "design 8.34.3: a side taken offers to install the site"));
        picker.Find(".sides__early").TextContent.ShouldBeEmpty();
    }

    /// <summary>Design 8.12.1: when the member's answer cannot be read, an early press is dropped with a message, not kept for a later read.</summary>
    [Fact]
    public async Task An_early_press_whose_answer_could_not_be_read_is_dropped_and_said_so()
    {
        var read = new TaskCompletionSource<ApiResult<MyBillRecordResponse>>();
        _appeals.OnEachTask("GetMineAsync", read.Task, Task.FromResult(Mine(null)));
        JSInterop.Setup<string?>("lt2Early.take", _ => true).SetResult("side-for");
        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        picker.Find(".sides__early").TextContent.ShouldNotBeEmpty("the press waits for the answer");

        await picker.InvokeAsync(() => ApiFake.Fail(read, "unreachable"));

        picker.WaitForAssertion(() => picker.Find(".sides__early").TextContent.ShouldBeEmpty());
        picker.Markup.ShouldContain(Text("Error.Network"));

        // A later action on the page reads the answer: the old press is not sent with it.
        await picker.InvokeAsync(() => Services.GetRequiredService<MyBillState>().Announce(Bill, new object()));
        picker.WaitForAssertion(() => picker.Find("#side-for").HasAttribute("disabled").ShouldBeFalse());
        _appeals.Calls.ShouldNotContain("TakePositionAsync");
    }

    /// <summary>Design 8.12.1: while an early press is sent the pair is busy, so another press cannot overtake it.</summary>
    [Fact]
    public async Task While_an_early_press_is_sent_both_pairs_are_busy_as_after_any_press()
    {
        var sent = new TaskCompletionSource<ApiResult>();
        _appeals.OnEach("GetMineAsync", Mine(null), Mine("for"));
        _appeals.OnTask("TakePositionAsync", sent.Task);
        JSInterop.Setup<string?>("lt2Early.take", _ => true).SetResult("side-for");

        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));

        picker.WaitForAssertion(() => _appeals.Calls.CountOf("TakePositionAsync").ShouldBe(1));
        picker.WaitForAssertion(() => picker.Find("#side-against").HasAttribute("disabled").ShouldBeTrue());
        picker.Find(".sides").GetAttribute("aria-busy").ShouldBe("true");

        await picker.InvokeAsync(() => sent.SetResult(ApiResult.Ok()));
        picker.WaitForAssertion(() => picker.Find("#side-against").HasAttribute("disabled").ShouldBeFalse());
        picker.Find(".sides").HasAttribute("aria-busy").ShouldBeFalse();
    }

    /// <summary>
    /// Design 8.12.1: a bill's page has two pairs. While one sends, the other is busy too: an opposite press there would otherwise be
    /// a second request at the same time, and the older choice could win.
    /// </summary>
    [Fact]
    public async Task While_one_pair_sends_the_other_pair_of_the_bill_takes_no_press_and_another_bills_pair_does()
    {
        var sent = new TaskCompletionSource<ApiResult>();
        _appeals.On("GetMineAsync", Mine(null));
        _appeals.OnTask("TakePositionAsync", sent.Task);
        var first = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        var again = Render<SidePicker>(p => p.Add(c => c.Number, Bill).Add(c => c.IdPrefix, "again-").Add(c => c.Short, true));
        var other = Render<SidePicker>(p => p.Add(c => c.Number, "XVP-0533").Add(c => c.IdPrefix, "other-"));

        first.Find("#side-for").Click();

        again.WaitForAssertion(() => again.Find("#again-side-against").HasAttribute("disabled").ShouldBeTrue());
        again.Find(".sides").GetAttribute("aria-busy").ShouldBe("true", "busy, not dimmed");
        other.Find("#other-side-against").HasAttribute("disabled").ShouldBeFalse();

        await first.InvokeAsync(() => sent.SetResult(ApiResult.Ok()));
        again.WaitForAssertion(() => again.Find("#again-side-against").HasAttribute("disabled").ShouldBeFalse());
        _appeals.Calls.CountOf("TakePositionAsync").ShouldBe(1);
    }

    /// <summary>
    /// Design 6.5: the consent is the person's, not one pair's. Once given, the page's other pair does not ask for it again, even when
    /// the side that followed was not saved.
    /// </summary>
    [Fact]
    public void A_consent_given_in_one_pair_counts_in_the_other_even_when_the_side_is_not_saved()
    {
        _appeals.On("GetMineAsync", ApiResult<MyBillRecordResponse>.Ok(new MyBillRecordResponse(null, [], null, [], null, false)));
        _appeals.On("TakePositionAsync", ApiResult.Fail(new ApiProblem { Status = 503, Code = "unavailable", Detail = "Bandykite vėliau." }));
        _me.On("GivePositionConsentAsync", ApiResult.Ok());
        var first = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        var again = Render<SidePicker>(p => p.Add(c => c.Number, Bill).Add(c => c.IdPrefix, "again-").Add(c => c.Short, true));

        first.Find("#side-for").Click();
        first.Find("input[type=checkbox]").Change(true);
        first.Find("[id$=consent-submit]").Click();
        first.WaitForAssertion(() => _appeals.Calls.CountOf("TakePositionAsync").ShouldBe(1));

        again.WaitForAssertion(() => again.Find("#again-side-against").HasAttribute("disabled").ShouldBeFalse());
        again.Find("#again-side-against").Click();

        again.FindAll("dialog").ShouldBeEmpty("the consent is given");
        again.WaitForAssertion(() => _appeals.Calls.CountOf("TakePositionAsync").ShouldBe(2));
        _me.Calls.CountOf("GivePositionConsentAsync").ShouldBe(1);
    }

    /// <summary>Design 8.5.4: the MP's own account takes no side; its early press waits until the page knows whose account it is, and is dropped.</summary>
    [Fact]
    public async Task An_early_press_on_the_mps_own_account_is_never_sent()
    {
        var account = new TaskCompletionSource<ApiResult<MeResponse>>();
        _appeals.On("GetMineAsync", Mine(null));
        _me.OnTask("GetAsync", account.Task);
        JSInterop.Setup<string?>("lt2Early.take", _ => true).SetResult("side-for");
        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        _appeals.Calls.ShouldNotContain("TakePositionAsync");

        await picker.InvokeAsync(() => account.SetResult(ApiResult<MeResponse>.Ok(MeFakes.MpAccount)));

        picker.WaitForAssertion(() => picker.Find("#side-mp-account").ShouldNotBeNull());
        _appeals.Calls.ShouldNotContain("TakePositionAsync");
    }

    private string Text(string key) => Services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<AppealUi>>()[key];

    /// <summary>
    /// Owner, 2026-12-28 and 2026-12-30: once a side is taken two quiet links offer what can follow, in the pair by the arguments too.
    /// Inviting copies the invitation link and says so beside the button; writing asks the arguments' island for its form.
    /// </summary>
    [Fact]
    public void With_a_side_two_links_offer_an_argument_and_an_invitation()
    {
        _appeals.On("GetMineAsync", Mine("for"));
        _me.On("GetInvitationAsync", ApiResult<MyInvitationResponse>.Ok(new MyInvitationResponse("ABCD-EFGH", "/prisijungti#kodas=ABCD-EFGH", 0, true, null, true)));
        string? asked = null;
        Services.GetRequiredService<MyBillState>().WriteAsked += number => asked = number;

        var again = Render<SidePicker>(p => p.Add(c => c.Number, Bill).Add(c => c.IdPrefix, "again-").Add(c => c.Short, true));

        var copy = JSInterop.Setup<bool?>("lt2Share.copy", _ => true).SetResult(true);
        JSInterop.Setup<bool?>("lt2Share.sheet", _ => true).SetResult(false);
        JSInterop.Setup<int>("lt2Share.begin").SetResult(7);

        again.Find("#again-side-invited").TextContent.ShouldBeEmpty();
        again.Find("#again-side-invite").Click();
        again.WaitForAssertion(() => again.Find("#again-side-invited").TextContent.ShouldBe("Nuoroda nukopijuota."));
        copy.VerifyInvoke("lt2Share.copy").Arguments.ShouldBe(["/seimas/XVP-0412#kodas=ABCD-EFGH", 7], "of this press");
        JSInterop.Invocations.Select(i => i.Identifier).Where(i => i.StartsWith("lt2Share.", StringComparison.Ordinal))
            .ShouldBe(["lt2Share.begin", "lt2Share.sheet", "lt2Share.copy"], "the copy is begun during the press, before the link is read");
        again.FindAll("#again-share-line").ShouldBeEmpty("the link itself is not shown");
        again.Find("#again-side-write").Click();
        asked.ShouldBe(Bill);
    }

    /// <summary>
    /// Design 8.11.5 (owner, 2026-12-29 and 2026-12-30): inviting works as "Dalintis" does, with the invitation link: a phone's share
    /// sheet, else a copied link; the text beside the button says it was copied, and why a link has no code. The line with the link opens
    /// only when it could not be copied.
    /// </summary>
    [Theory]
    [InlineData(true, true, false, "")]
    [InlineData(false, true, false, "Jūsų kvietimo kodas šiuo metu neveikia, todėl nuoroda atveria projektą be jo. Daugiau – paskyros puslapyje.")]
    [InlineData(true, false, true, "Nuoroda nukopijuota.")]
    [InlineData(false, false, true, "Nuoroda nukopijuota. Jūsų kvietimo kodas šiuo metu neveikia, todėl nuoroda atveria projektą be jo. Daugiau – paskyros puslapyje.")]
    [InlineData(true, false, false, "Nepavyko nukopijuoti: pažymėkite nuorodą ir nukopijuokite patys.")]
    public void Inviting_opens_the_phones_share_sheet_or_copies_the_invitation_link(bool usable, bool shown, bool copied, string said)
    {
        _appeals.On("GetMineAsync", Mine("for"));
        _me.On("GetInvitationAsync", ApiResult<MyInvitationResponse>.Ok(new MyInvitationResponse("ABCD-EFGH", "/prisijungti#kodas=ABCD-EFGH", 0, usable, null, usable)));
        JSInterop.Setup<bool?>("lt2Share.copy", _ => true).SetResult(copied);
        var sheet = JSInterop.Setup<bool?>("lt2Share.sheet", _ => true).SetResult(shown);

        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        picker.Find("#side-invite").Click();

        picker.WaitForAssertion(() => picker.Find("#side-invited").TextContent.ShouldBe(said));
        picker.FindAll("#share-line").Count.ShouldBe(shown || copied ? 0 : 1);
        JSInterop.Invocations["lt2Share.copy"].Count.ShouldBe(shown ? 0 : 1);
        sheet.VerifyInvoke("lt2Share.sheet").Arguments[0].ShouldBe(usable ? "/seimas/XVP-0412#kodas=ABCD-EFGH" : "/seimas/XVP-0412");
    }

    /// <summary>Before the island runs a press on either link would be lost, so both wait disabled, as every island control does.</summary>
    [Fact]
    public void The_two_links_wait_disabled_until_the_page_can_answer_them()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        _appeals.On("GetMineAsync", Mine("for"));

        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));

        picker.Find("#side-write").HasAttribute("disabled").ShouldBeTrue();
        picker.Find("#side-invite").HasAttribute("disabled").ShouldBeTrue();
    }

    /// <summary>A window whose page has no share script, or a link that cannot be read: the line opens instead, never nothing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_invitation_that_cannot_be_read_or_copied_opens_the_line(bool scripted)
    {
        _appeals.On("GetMineAsync", Mine("for"));
        _me.On("GetInvitationAsync", ApiResult<MyInvitationResponse>.Fail(new ApiProblem { Status = 503, Code = "unavailable", Detail = "Bandykite vėliau." }));
        if (!scripted)
        {
            JSInterop.Setup<int>("lt2Share.begin").SetException(new Microsoft.JSInterop.JSException("lt2Share is undefined"));
            JSInterop.Setup<bool>("lt2Share.drop", _ => true).SetException(new Microsoft.JSInterop.JSException("lt2Share is undefined"));
        }

        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        picker.Find("#side-invite").Click();

        picker.WaitForAssertion(() => picker.Markup.ShouldContain("Bandykite vėliau."));
        picker.Find("#side-invited").TextContent.ShouldBeEmpty("nothing was copied");
        JSInterop.Invocations["lt2Share.drop"].Count.ShouldBe(1, "the copy begun with the press does not wait for ever");
    }

    /// <summary>
    /// Design 8.11.5: "Dalintis", or another press, came before the invitation link did: the clipboard is the later press's, so this one says
    /// nothing, opens nothing and copies nothing, also when its link could not be read.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_invitation_a_later_press_took_the_place_of_does_nothing_more(bool read)
    {
        _appeals.On("GetMineAsync", Mine("for"));
        var invitation = new TaskCompletionSource<ApiResult<MyInvitationResponse>>();
        _me.OnTask("GetInvitationAsync", invitation.Task);
        JSInterop.Setup<int>("lt2Share.begin").SetResult(3);
        JSInterop.Setup<bool?>("lt2Share.sheet", _ => true).SetResult(null);
        JSInterop.Setup<bool>("lt2Share.drop", _ => true).SetResult(true);
        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        var press = picker.Find("#side-invite").ClickAsync();

        await picker.InvokeAsync(() => invitation.SetResult(read
            ? ApiResult<MyInvitationResponse>.Ok(new MyInvitationResponse("ABCD-EFGH", "/prisijungti#kodas=ABCD-EFGH", 0, true, null, true))
            : ApiResult<MyInvitationResponse>.Fail(new ApiProblem { Status = 503, Code = "unavailable", Detail = "Bandykite vėliau." })));
        await press;

        picker.Find("#side-invited").TextContent.ShouldBeEmpty();
        picker.FindAll("#share-line").ShouldBeEmpty();
        JSInterop.Invocations["lt2Share.copy"].ShouldBeEmpty();
    }

    /// <summary>The page left while the link is read: the press ends, so the next page's clipboard and share sheet are left alone.</summary>
    [Fact]
    public async Task Leaving_the_page_ends_a_press_still_waiting_for_its_link()
    {
        _appeals.On("GetMineAsync", Mine("for"));
        _me.OnTask("GetInvitationAsync", new TaskCompletionSource<ApiResult<MyInvitationResponse>>().Task);
        JSInterop.Setup<int>("lt2Share.begin").SetResult(3);
        _ = Render<SidePicker>(p => p.Add(c => c.Number, Bill)).Find("#side-invite").ClickAsync();

        await DisposeComponentsAsync();

        JSInterop.Invocations["lt2Share.drop"].ShouldHaveSingleItem().Arguments.ShouldBe([3]);
    }

    /// <summary>
    /// Design 6.2, 8.12.1 (owner, 2026-12-29): right after a side is taken one line invites whoever can confirm their identity and has not; a
    /// later visit has none, and taking the side back takes the line away.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Right_after_a_side_is_taken_who_can_confirm_their_identity_is_invited_to(bool invited)
    {
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(new MeResponse { RegistrationComplete = true, IdentityInvited = invited }));
        _appeals.On("GetMineAsync", Mine("for"));
        Render<SidePicker>(p => p.Add(c => c.Number, Bill)).FindAll("#side-identity").ShouldBeEmpty("the side was taken on an earlier visit");

        _appeals.OnEach("GetMineAsync", Mine("against"), Mine(null));
        _appeals.On("TakePositionAsync", ApiResult.Ok());
        _appeals.On("ClearPositionAsync", ApiResult.Ok());
        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        picker.FindAll(".sides button")[1].Click();
        picker.WaitForAssertion(() => picker.FindAll(".sides button")[1].GetAttribute("aria-pressed").ShouldBe("true"));
        picker.FindAll("#side-identity a").Select(a => a.GetAttribute("href")).ShouldBe(invited ? ["/paskyra/saugumas#identity&tikslas=%2Fseimas%2F" + Bill] : []);

        picker.FindAll(".sides button")[1].Click();
        picker.WaitForAssertion(() => picker.FindAll(".side-next").ShouldBeEmpty());
        picker.FindAll("#side-identity").ShouldBeEmpty();
    }

    /// <summary>
    /// Design 6.2 (owner, 2026-12-31): who comes back from confirming finds under their side that it is done; a link with the same words says
    /// it to nobody else, and the pair by the arguments does not repeat it. When the numbers change is said only while confirmed persons are
    /// counted, and never as that night's: a few who joined wait for more (6.6).
    /// </summary>
    [Theory]
    [InlineData("person", "#side-confirmed", true, "Tapatybė patvirtinta. Patvirtintų asmenų skaičius atnaujiname naktimis, kai susidaro pakankamai didelės grupės.")]
    [InlineData("person", "#side-confirmed", false, "Tapatybė patvirtinta.")]
    [InlineData("person", "#side-confirmed", null, "Tapatybė patvirtinta.")]
    [InlineData("email", "#side-confirmed", true, null)]
    [InlineData("person", "", true, null)]
    public void Who_comes_back_from_confirming_reads_that_it_is_done(string level, string fragment, bool? counting, string? line)
    {
        _identity.On("GetAsync", counting is { } counted
            ? ApiResult<IdentityConfirmationResponse>.Ok(new IdentityConfirmationResponse(true, DateTimeOffset.UnixEpoch, false) { Counting = counted })
            : ApiResult<IdentityConfirmationResponse>.Fail(new ApiProblem { Status = 503, Code = "unavailable" }));
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(new MeResponse { RegistrationComplete = true, VerificationLevel = level }));
        _appeals.On("GetMineAsync", Mine("for"));
        JSInterop.Setup<string>("location.toString").SetResult($"http://localhost/seimas/{Bill}{fragment}");
        var picker = Render<SidePicker>(p => p.Add(c => c.Number, Bill));

        picker.FindAll("#side-confirmed").Select(l => l.TextContent)
            .ShouldBe(line is null ? [] : [line]);
        Render<SidePicker>(p => p.Add(c => c.Number, Bill).Add(c => c.IdPrefix, "again-").Add(c => c.Short, true)).FindAll("#side-confirmed").ShouldBeEmpty();
    }

    /// <summary>
    /// On a phone and in a low window the pair by the arguments hides its invitation, so a side taken with it invites in the voting sheet
    /// (design 8.12.1). The sheet's own press is not repeated by the arguments, and taking the side back with either pair ends it in both.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_side_taken_by_the_arguments_invites_in_the_voting_sheet_too(bool invited)
    {
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(new MeResponse { RegistrationComplete = true, IdentityInvited = invited }));
        _appeals.OnEach("GetMineAsync", Mine(null), Mine("for"), Mine(null), Mine("against"), Mine(null));
        _appeals.On("TakePositionAsync", ApiResult.Ok());
        _appeals.On("ClearPositionAsync", ApiResult.Ok());
        var sheet = Render<SidePicker>(p => p.Add(c => c.Number, Bill));
        var again = Render<SidePicker>(p => p.Add(c => c.Number, Bill).Add(c => c.IdPrefix, "again-").Add(c => c.Short, true));

        void Press(IRenderedComponent<SidePicker> picker, string id, string side, bool pressed)
        {
            picker.Find("#" + id).Click();
            foreach (var (pair, prefix) in new[] { (sheet, ""), (again, "again-") })
            {
                pair.WaitForAssertion(() => pair.Find($"#{prefix}side-{side}").GetAttribute("aria-pressed").ShouldBe(pressed ? "true" : "false"));
            }
        }

        Press(again, "again-side-for", "for", true);
        sheet.FindAll("#side-identity a").Select(a => a.GetAttribute("href")).ShouldBe(invited ? ["/paskyra/saugumas#identity&tikslas=%2Fseimas%2F" + Bill] : []);
        Press(sheet, "side-for", "for", false);
        sheet.FindAll("#side-identity").ShouldBeEmpty();
        again.FindAll("#again-side-identity").ShouldBeEmpty();

        Press(sheet, "side-against", "against", true);
        sheet.FindAll("#side-identity").Count.ShouldBe(invited ? 1 : 0);
        again.FindAll("#again-side-identity").ShouldBeEmpty("said where it was pressed");
        Press(again, "again-side-against", "against", false);
        sheet.FindAll("#side-identity").ShouldBeEmpty();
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
            .Add(c => c.Threshold, Threshold(40)).Add(c => c.Seimas, new SeimasVoteView(-60865, "Svarstymas", "2026-05-19", 74, 44, 10, true, false, null)));

        sheet.Find("#seimas-numbers .side-counts").TextContent.ShouldBe("74 už · 44 prieš · 10 susilaikė");
        sheet.Find("#seimas-vote-page").GetAttribute("href").ShouldBe("/seimas/balsavimai/-60865");
        sheet.FindAll("#side-numbers .splitbar").Count.ShouldBe(2);
    }

    /// <summary>The MP's own account takes no side (design 8.5.4): no second pair by the arguments.</summary>
    [Fact]
    public void The_mps_own_account_is_not_asked_again()
    {
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(MeFakes.MpAccount));

        Render<BillSidesAgain>(p => p.Add(c => c.Number, Bill).Add(c => c.Counts, new SideCountsResponse(1, 1, 0, 0))).Markup.Trim().ShouldBeEmpty();
    }
}
