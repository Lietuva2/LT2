using System.Reflection;
using Bunit;
using Bunit.Rendering;
using Bunit.TestDoubles;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Agenda;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Digests;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Agenda;
using Lt2.Web.Client.Appeals;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.7: the front page's member islands. "Jūsų projektai" lists the member's own bills of the agenda, each with its
/// date, their own side or "Dar nenurodėte, ko prašote", the last vote and what is new (no share link: owner, 2026-11-19);
/// the rows' marks carry "Sekate" and what is new on a followed bill, and the side in words where there are no buttons. A coming bill's side column ("Taking a side in the row") offers "už" and
/// "prieš": one press saves the side, the pressed button shows it and, pressed again, takes it back (owner, 2026-11-18: no
/// "Atsiimti"), the first side asks for the
/// positions consent in the row, and after the member's own action the row shows the bill's live numbers while the other
/// islands follow without a reload. Nothing shows or can be pressed before the member's own answer has loaded, and all the
/// islands share one request.
/// </summary>
public sealed class MyAgendaTests : BunitContext
{
    private const string Sided = "XVP-0412";
    private const string Followed = "XVP-0533";
    private const string Other = "XVP-0618";

    /// <summary>A followed bill on the agenda that the page's rows do not show (owner, 2026-11-18: a few rows a day).</summary>
    private const string Beyond = "XVP-0700";

    private static readonly DateOnly Today = Display.Today(TimeProvider.System);

    private static readonly DateTimeOffset TwoDaysAgo = DateTimeOffset.UtcNow.AddDays(-2);

    private static FollowedBillResponse Bill(string number, int? plannedIn = null, DateTimeOffset? voted = null) => new(
        number, "Pataisa " + number, plannedIn is { } days ? new PlannedDateResponse(Today.AddDays(days), "consideration", null, false) : null,
        voted is { } at ? new FollowedVoteResponse(77, "consideration", at, false, 69, 31, 18) : null);

    private static ApiResult<MyFollowsResponse> Follows(params FollowedBillResponse[] bills) => ApiResult<MyFollowsResponse>.Ok(new MyFollowsResponse(bills, [], []));

    /// <summary>The page's copy of a bill's numbers: nobody yet (up to a minute old).</summary>
    private static readonly AgendaRecordResponse NobodyYet = new(null, "open", new SideCountsResponse(0, 0, 0, 0), new ThresholdResponse(1000, "default", null, 0, false, false));

    private readonly ApiFake _bills;
    private readonly ApiFake _follows;
    private readonly ApiFake _me;
    private readonly ApiFake _appeals;
    private readonly BunitAuthorizationContext _auth;

    public MyAgendaTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        var bills = DispatchProxy.Create<IMyBillsApi, ApiFake>();
        _bills = (ApiFake)(object)bills;
        var follows = DispatchProxy.Create<IFollowsApi, ApiFake>();
        _follows = (ApiFake)(object)follows;
        Services.AddSingleton(follows);
        var me = DispatchProxy.Create<IMeApi, ApiFake>();
        _me = (ApiFake)(object)me;
        var appeals = DispatchProxy.Create<IAppealsApi, ApiFake>();
        _appeals = (ApiFake)(object)appeals;
        Services.AddSingleton(bills);
        Services.AddSingleton(me);
        Services.AddSingleton(appeals);
        var digests = DispatchProxy.Create<IDigestsApi, ApiFake>();
        Services.AddSingleton(digests);
        Services.AddSingleton(DispatchProxy.Create<IModerationApi, ApiFake>());
        _auth = AddAuthorization();
        _auth.SetAuthorized("member@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        _bills.On("GetAsync", Answer(consent: true, new MyBillResponse(Followed, null, true), new MyBillResponse(Sided, "for", true)));
        _follows.On("GetMineAsync", Follows(Bill(Followed, plannedIn: 1, voted: TwoDaysAgo), Bill(Sided, plannedIn: 3)));
        _me.On("GivePositionConsentAsync", ApiResult.Ok());
        _appeals.On("TakePositionAsync", ApiResult.Ok());
        _appeals.On("ClearPositionAsync", ApiResult.Ok());
        _appeals.On("GetRecordAsync", ApiResult<BillRecordResponse>.Ok(Live(Other, 1, 0)));
    }

    private static ApiResult<MyBillsResponse> Answer(bool consent, params MyBillResponse[] rows) => ApiResult<MyBillsResponse>.Ok(new MyBillsResponse(rows, consent));

    private static BillRecordResponse Live(string number, int forCount, int againstCount) => new(
        Guid.CreateVersion7(), new BillRefResponse(number, "Atliekų tvarkymo įstatymo pataisa"), "open", "", null,
        new SideCountsResponse(forCount, 0, againstCount, 0), new ThresholdResponse(1000, "default", null, forCount + againstCount, false, false), []);

    private string Text(string key) => Services.GetRequiredService<IStringLocalizer<AppealUi>>()[key];

    /// <summary>A row's side column alone, rendered in a turn of its own and settled (its request answered and shown).</summary>
    private IRenderedComponent<MyAgendaSide> Side(string number, string place, AgendaRecordResponse? record = null)
    {
        var side = Render<MyAgendaSide>(p => p
            .Add(c => c.Number, number).Add(c => c.Place, place).Add(c => c.Record, record ?? NobodyYet));
        Settle();
        return side;
    }

    /// <summary>A row's mark alone, rendered in a turn of its own and settled.</summary>
    private IRenderedComponent<MyAgendaMark> Mark(string number, string place, bool sideless = false)
    {
        var mark = Render<MyAgendaMark>(p => p.Add(c => c.Number, number).Add(c => c.Place, place).Add(c => c.Sideless, sideless));
        Settle();
        return mark;
    }

    /// <summary>"Jūsų projektai" alone, rendered in a turn of its own and settled.</summary>
    private IRenderedComponent<MyAgendaPanel> Panel()
    {
        var panel = Render<MyAgendaPanel>();
        Settle();
        return panel;
    }

    /// <summary>One row's island as the page places it: the mark and, with a record, the side column.</summary>
    private sealed record Row(string Number, string Place, AgendaRecordResponse? Record = null);

    /// <summary>
    /// A page's islands starting in the same turn, as the browser starts them: "Jūsų projektai" (when asked) and each row's
    /// island; settled.
    /// </summary>
    private IRenderedComponent<ContainerFragment> Page(bool panel, params Row[] rows)
    {
        var page = Render(b =>
        {
            if (panel)
            {
                b.OpenComponent<MyAgendaPanel>(0);
                b.CloseComponent();
            }

            foreach (var row in rows)
            {
                b.OpenComponent<MyAgendaItem>(1);
                b.SetKey(row.Place);
                b.AddComponentParameter(2, nameof(MyAgendaItem.Number), row.Number);
                b.AddComponentParameter(3, nameof(MyAgendaItem.Place), row.Place);
                b.AddComponentParameter(4, nameof(MyAgendaItem.Record), row.Record);
                b.CloseComponent();
            }
        });
        Settle();
        return page;
    }

    private static IRenderedComponent<MyAgendaSide> SideOf(IRenderedComponent<ContainerFragment> page, string place) =>
        page.FindComponents<MyAgendaSide>().Single(c => c.Instance.Place == place);

    private static IRenderedComponent<MyAgendaMark> MarkOf(IRenderedComponent<ContainerFragment> page, string place) =>
        page.FindComponents<MyAgendaMark>().Single(c => c.Instance.Place == place);

    /// <summary>
    /// Lets the turn the islands started in end: the shared state sends the numbers gathered in it once that turn has run (a
    /// work item posted to the renderer), and the fakes answer at once, so one more item on the renderer's queue runs after it.
    /// </summary>
    private void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            Renderer.Dispatcher.InvokeAsync(() => { }).GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// Owner, 2026-11-19 ("the same like start page"): the row's mark says what is new on a followed bill, as "Jūsų projektai"
    /// does (design 8.11.8), as a small link to the bill's page, from the same answer: no request of its own.
    /// </summary>
    [Fact]
    public void A_rows_mark_says_what_is_new_on_a_followed_bill_as_a_link_to_it()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.On("GetAsync", Answer(consent: true,
            new MyBillResponse(Followed, null, true, new BillNewsCountsResponse(1, 3, 0, 0)), new MyBillResponse(Sided, "for", true)));

        var page = Page(panel: false, new Row(Followed, "2026-11-19-XVP-0533"), new Row(Sided, "2026-11-19-XVP-0412"));

        var news = page.Find("#home-new-2026-11-19-XVP-0533");
        news.TextContent.ShouldBe("1 naujas argumentas · 3 nauji komentarai");
        news.GetAttribute("href").ShouldBe("/seimas/XVP-0533");
        MarkOf(page, "2026-11-19-XVP-0412").FindAll("a").ShouldBeEmpty("nothing new, no line");
        _bills.Calls.ShouldBe(["GetAsync"], "the marks share the page's one answer");
    }

    [Fact]
    public void While_the_server_prerenders_nothing_of_the_member_is_asked_or_shown_and_an_early_press_is_kept()
    {
        SetRendererInfo(new RendererInfo("Server", isInteractive: false));

        var panel = Panel();
        var mark = Mark(Sided, "2026-11-19-XVP-0412");
        var side = Side(Sided, "2026-11-19-XVP-0412");

        // Only the panel's frame with its heading and the preloader, holding the agenda's place: nothing of the member's.
        panel.Find("#my-agenda-waiting").GetAttribute("aria-busy").ShouldBe("true");
        panel.Find("#my-agenda-waiting > .row.list-head:first-child > #h-my-agenda").TextContent.ShouldBe(Text("Mine.Title"));
        panel.FindAll("li").ShouldBeEmpty();
        panel.FindAll("a").ShouldBeEmpty();
        _follows.Calls.ShouldBeEmpty();
        mark.Markup.Trim().ShouldBeEmpty();
        side.FindAll("#home-nobody-2026-11-19-XVP-0412").ShouldBeEmpty("the sides stand there instead, as for anyone (owner, 2026-11-19)");
        side.FindAll(".tl-ask button").Select(b => b.HasAttribute("data-early-press")).ShouldBe([true, true]);
        side.FindAll(".tl-ask button").Select(b => b.GetAttribute("aria-pressed")).ShouldBe(["false", "false"], "nobody's side");
        side.FindAll(".tl-ask button[title]").ShouldBeEmpty();
        _bills.Calls.ShouldBeEmpty();
        _me.Calls.ShouldBeEmpty();
        _appeals.Calls.ShouldBeEmpty();
    }

    /// <summary>
    /// Design 8.7: a press in a list's row before the island has started is taken once the member's answer is read, by a member who has
    /// long consented too: the answer is not known when the island first draws the row.
    /// </summary>
    [Fact]
    public async Task An_early_press_in_a_row_takes_the_side_once_the_members_answer_is_read()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        var read = new TaskCompletionSource<ApiResult<MyBillsResponse>>();
        _bills.OnEachTask("GetAsync", read.Task, Task.FromResult(Answer(consent: true, new MyBillResponse(Other, "for", true))));
        const string place = "2026-11-19-XVP-0618";
        JSInterop.Setup<string?>("lt2Early.take", _ => true).SetResult($"home-for-{place}");

        var side = Side(Other, place);
        _appeals.Calls.ShouldBeEmpty("whose side it is and whether they consented is not known yet");
        side.Find(".sides__early").TextContent.ShouldNotBeEmpty();

        await side.InvokeAsync(() => read.SetResult(Answer(consent: true, new MyBillResponse(Other, null, false))));

        side.WaitForAssertion(() => side.Find($"#home-for-{place}").GetAttribute("aria-pressed").ShouldBe("true"));
        _appeals.Calls.CountOf("TakePositionAsync").ShouldBe(1);
        side.FindAll("dialog").ShouldBeEmpty("no consent is asked for a second time");
        side.Find(".sides__early").TextContent.ShouldBeEmpty();
        var taken = JSInterop.Invocations["lt2Early.take"][0].Arguments;
        taken[0].ShouldBe(Other, "the row asks for a press on its own bill only");
        ((IEnumerable<string>)taken[1]!).ShouldBe([$"home-for-{place}", $"home-against-{place}"]);
    }

    /// <summary>
    /// The panel's frame stands in its place from the first paint until the member's answer comes, so the agenda below does not
    /// move down by the whole panel when it fills in.
    /// </summary>
    [Fact]
    public void Until_the_members_answer_comes_the_panel_is_its_frame_and_then_the_panel_in_the_same_place()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        var answer = new TaskCompletionSource<ApiResult<MyFollowsResponse>>();
        _follows.OnTask("GetMineAsync", answer.Task);

        var panel = Panel();

        panel.Find("#my-agenda-waiting h2").TextContent.ShouldBe(Text("Mine.Title"));
        panel.Find("#my-agenda-waiting").ClassList.ShouldContain("my-agenda");
        panel.FindAll("#my-agenda-waiting .preloader--cards .preloader__row").Count.ShouldBe(3, "design 8.16.7: pale cards until the answer");

        answer.SetResult(Follows(Bill(Followed, plannedIn: 1), Bill(Sided, plannedIn: 3)));
        panel.WaitForAssertion(() => panel.FindAll("#my-agenda li").Count.ShouldBe(2));
        panel.FindAll("#my-agenda-waiting").ShouldBeEmpty();
        panel.FindAll(".preloader").ShouldBeEmpty();
    }

    [Fact]
    public void A_visitor_gets_no_frame()
    {
        SetRendererInfo(new RendererInfo("Server", isInteractive: false));
        _auth.SetNotAuthorized();

        Panel().Markup.Trim().ShouldBeEmpty();
    }

    /// <summary>Design 8.5.4 (owner, 2026-11-17): the MP's own account takes no side; its rows keep the numbers only.</summary>
    [Fact]
    public void The_mps_own_account_gets_no_sides_in_the_rows()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.On("GetAsync", ApiResult<MyBillsResponse>.Ok(new MyBillsResponse([], false, MpAccount: true)));

        var side = Side(Other, "2026-11-19-XVP-0618", new AgendaRecordResponse(null, "open", new SideCountsResponse(5, 5, 2, 2), new ThresholdResponse(100, "default", null, 7, false, false)));

        side.FindAll(".tl-ask").ShouldBeEmpty();
        side.FindAll("button").ShouldBeEmpty();
        Flat(side.Find("#home-counts-2026-11-19-XVP-0618").TextContent).ShouldBe("5 už · 2 prieš", "the numbers stay");
    }

    [Fact]
    public void Each_side_button_names_the_whole_request_with_the_bills_number()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));

        var side = Side(Other, "2026-11-19-XVP-0618");

        side.Find("#home-for-2026-11-19-XVP-0618").GetAttribute("aria-label").ShouldBe("Prašau balsuoti už projektą XVP-0618");
        side.Find("#home-against-2026-11-19-XVP-0618").GetAttribute("aria-label").ShouldBe("Prašau balsuoti prieš projektą XVP-0618");
        side.Find("#home-for-2026-11-19-XVP-0618").TextContent.ShouldBe(Text("Side.Short.for"));
        side.Find(".tl-ask .small").TextContent.ShouldBe(Text("Agenda.Ask"));
    }

    [Fact]
    public void The_panel_lists_only_the_members_own_bills_with_their_side_and_the_last_vote_and_no_share_link()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));

        var panel = Panel();

        panel.FindAll("#my-agenda li").Select(li => li.Id).ShouldBe(["my-agenda-XVP-0533", "my-agenda-XVP-0412"], "the member's own, by planned date");
        var followed = panel.Find("#my-agenda-XVP-0533");
        followed.TextContent.ShouldContain(Text("Mine.NoSideAction"));
        followed.TextContent.ShouldContain($"{Display.Day(Today.AddDays(1))}");
        followed.TextContent.ShouldContain($"{Display.Day(TwoDaysAgo)}: už 69, prieš 31, susilaikė 18");
        var sided = panel.Find("#my-agenda-XVP-0412");
        sided.QuerySelector(".choice--for")!.TextContent.ShouldBe(Text("Mine.Side.for"));
        panel.FindAll("#my-agenda button").Select(b => b.Id).ShouldBe(
            ["my-agenda-unfollow-XVP-0412", "my-agenda-unfollow-XVP-0533"], ignoreOrder: true,
            "only \"Nebesekti\" on each row (owner, 2026-12-05); no share link, a side or not (owner, 2026-11-19: the bill's page keeps it)");
        // Design 8.16.5 (owner, 2026-11-21): the heading row is the sheet's first child and stays at the top of the screen.
        panel.Find("#my-agenda > .row.list-head:first-child > #h-my-agenda").TextContent.ShouldBe(Text("Mine.Title"));
        _me.Calls.ShouldNotContain("GetInvitationAsync", "the panel reads no invitation");
        _bills.Calls.ShouldBe(["GetAsync"], "one request for the bills it lists");
        ((MyBillsQuery)_bills.Arguments[0][0]!).Numbers.ShouldBe([Followed, Sided]);
    }

    /// <summary>The member's own answer did not come: the panel says so under its heading, which stays at the top as ever.</summary>
    [Fact]
    public void A_panel_whose_answer_failed_says_so_under_its_sticky_heading()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _follows.On("GetMineAsync", ApiResult<MyFollowsResponse>.Fail(new ApiProblem { Status = 500, Code = "server-error" }));

        var panel = Panel();

        panel.WaitForAssertion(() => panel.Find("#my-agenda-failed > .row.list-head:first-child > #h-my-agenda").TextContent.ShouldBe(Text("Mine.Title")));
        panel.FindAll("#my-agenda").ShouldBeEmpty();
    }

    /// <summary>
    /// Owner, 2026-11-18: the timeline shows a few rows a day, so "Jūsų projektai" finds the member's followed bills on the
    /// agenda or voted on in the last week from their own follows, not from the rows shown; their sides come in a request of
    /// their own, and a followed bill neither planned nor voted on this week stays out.
    /// </summary>
    [Fact]
    public void The_panel_finds_followed_bills_of_the_agenda_beyond_the_rows_shown()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.OnEach("GetAsync",
            Answer(consent: true, new MyBillResponse(Followed, null, true), new MyBillResponse(Sided, "for", true)),
            Answer(consent: true, new MyBillResponse(Beyond, "against", true)));

        // The follows come after the rows' islands have asked, as over the network.
        var followsRead = new TaskCompletionSource<ApiResult<MyFollowsResponse>>();
        _follows.OnTask("GetMineAsync", followsRead.Task);
        var page = Page(panel: true, new Row(Followed, "2026-11-19-XVP-0533"), new Row(Sided, "2026-11-19-XVP-0412"), new Row(Other, "2026-11-19-XVP-0618"));
        _ = page.InvokeAsync(() => followsRead.SetResult(Follows(
            Bill(Beyond, plannedIn: 5), Bill("XVP-0800", voted: DateTimeOffset.UtcNow.AddDays(-30)), Bill(Followed, voted: TwoDaysAgo), Bill(Sided, plannedIn: 3))));
        Settle();
        var panel = page.FindComponent<MyAgendaPanel>();

        panel.WaitForAssertion(() => panel.FindAll("#my-agenda li").Select(li => li.Id)
            .ShouldBe(["my-agenda-XVP-0412", "my-agenda-XVP-0700", "my-agenda-XVP-0533"], "planned by date, then voted"));
        panel.Find("#my-agenda-XVP-0700 .choice--against").TextContent.ShouldBe(Text("Mine.Side.against"));
        _bills.Calls.ShouldBe(["GetAsync", "GetAsync"]);
        ((MyBillsQuery)_bills.Arguments[0][0]!).Numbers.ShouldBe([Followed, Sided, Other], "the rows' one request");
        ((MyBillsQuery)_bills.Arguments[1][0]!).Numbers.ShouldBe([Beyond], "only the bills the rows did not ask about");
    }

    [Fact]
    public void The_panels_scope_is_the_agenda_and_the_last_week_and_its_requests_keep_within_the_limit()
    {
        var now = DateTimeOffset.UtcNow;
        var listed = MyAgendaState.OnTheAgenda(
            [Bill("XVP-0003", voted: now.AddDays(-1)), Bill("XVP-0002", plannedIn: 4), Bill("XVP-0009", voted: now.AddDays(-8)), Bill("XVP-0001", plannedIn: 2, voted: now.AddDays(-20))],
            now);
        listed.Select(b => b.Number).ShouldBe(["XVP-0001", "XVP-0002", "XVP-0003"]);

        var many = Enumerable.Range(1, MyBillsQuery.MaxNumbers * 2 + 1).Select(i => $"XVP-{i:0000}").ToList();
        var requests = MyAgendaState.Requests(many).ToList();
        requests.Select(r => r.Count).ShouldBe([MyBillsQuery.MaxNumbers, MyBillsQuery.MaxNumbers, 1]);
        requests.SelectMany(r => r).ShouldBe(many);
    }

    /// <summary>
    /// Owner, 2026-12-05: a row unfollowed in the panel stays in its place until the page is read again, so a mistake is undone
    /// with one press; a row followed again, or one never unfollowed, comes only from the answer.
    /// </summary>
    [Fact]
    public void An_unfollowed_row_stays_in_its_place_until_the_page_is_read_again()
    {
        var first = new MyAgendaRow(Bill("XVP-0001", plannedIn: 1), null);
        var second = new MyAgendaRow(Bill("XVP-0002", plannedIn: 2), "for");
        var third = new MyAgendaRow(Bill("XVP-0003", plannedIn: 3), null);
        IReadOnlyList<MyAgendaRow> shown = [first, second, third];

        MyAgendaState.KeepUnfollowed([first, third], shown, new HashSet<string> { "XVP-0002" })
            .Select(r => r.Bill.Number).ShouldBe(["XVP-0001", "XVP-0002", "XVP-0003"]);
        MyAgendaState.KeepUnfollowed([first, third], shown, new HashSet<string>())
            .Select(r => r.Bill.Number).ShouldBe(["XVP-0001", "XVP-0003"], "a row nobody unfollowed here goes");
        MyAgendaState.KeepUnfollowed([first, second, third], shown, new HashSet<string> { "XVP-0002" })
            .Select(r => r.Bill.Number).ShouldBe(["XVP-0001", "XVP-0002", "XVP-0003"], "followed again: once, from the answer");
        MyAgendaState.KeepUnfollowed([first], null, new HashSet<string> { "XVP-0002" })
            .Select(r => r.Bill.Number).ShouldBe(["XVP-0001"], "the first read has nothing to keep");
    }

    /// <summary>Owner, 2026-12-05: "Nebesekti" in the panel keeps the row with "Sekti", which follows the bill again.</summary>
    [Fact]
    public void The_panels_unfollow_keeps_the_row_and_its_follow_undoes_it()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _follows.On("UnfollowBillAsync", ApiResult.Ok());
        _follows.On("FollowBillAsync", ApiResult.Ok());
        var panel = Panel();

        _follows.On("GetMineAsync", Follows(Bill(Sided, plannedIn: 3)));
        panel.Find("#my-agenda-unfollow-XVP-0533").Click();

        panel.WaitForAssertion(() =>
        {
            var button = panel.Find("#my-agenda-unfollow-XVP-0533");
            button.TextContent.ShouldBe(Text("Follow.Follow"));
            button.GetAttribute("aria-pressed").ShouldBe("false");
        });
        panel.FindAll("#my-agenda li").Select(li => li.Id).ShouldBe(["my-agenda-XVP-0533", "my-agenda-XVP-0412"], "the row keeps its place");

        _follows.On("GetMineAsync", Follows(Bill(Followed, plannedIn: 1, voted: TwoDaysAgo), Bill(Sided, plannedIn: 3)));
        panel.Find("#my-agenda-unfollow-XVP-0533").Click();

        panel.WaitForAssertion(() => panel.Find("#my-agenda-unfollow-XVP-0533").TextContent.ShouldBe(Text("Follow.Unfollow")));
        _follows.Calls.ShouldContain("UnfollowBillAsync");
        _follows.Calls.ShouldContain("FollowBillAsync");
        panel.FindAll("#my-agenda li").Select(li => li.Id).ShouldBe(["my-agenda-XVP-0533", "my-agenda-XVP-0412"]);
    }

    /// <summary>
    /// Owner, 2026-11-17 ("followed only"): a side alone puts no bill in "Jūsų projektai"; the row's own island still shows the
    /// side, from the same answer.
    /// </summary>
    [Fact]
    public void The_panel_lists_only_followed_bills_and_a_side_alone_stays_in_its_row()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.On("GetAsync", Answer(consent: true, new MyBillResponse(Followed, null, true), new MyBillResponse(Sided, "for", false)));
        _follows.On("GetMineAsync", Follows(Bill(Followed, plannedIn: 1)));

        var panel = Panel();

        panel.FindAll("#my-agenda li").Select(li => li.Id).ShouldBe(["my-agenda-XVP-0533"]);
        var side = Side(Sided, "2026-11-19-XVP-0412");
        side.Find("#home-for-2026-11-19-XVP-0412").GetAttribute("aria-pressed").ShouldBe("true");
    }

    /// <summary>
    /// Design 8.7 (owner, 2026-12-28): the words "Jūs prašote balsuoti už" and "Dar nenurodėte, ko prašote" stand only where a row has no
    /// buttons to show it (a vote's, a finished bill's); "Sekate" stands on the tags' line in every row, and a row with neither words nor
    /// anything new has no empty line.
    /// </summary>
    [Fact]
    public void The_members_side_is_said_in_words_only_in_a_row_without_the_buttons()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));

        var withButtons = Mark(Sided, "2026-11-19-XVP-0412");
        withButtons.Find("#home-follows-2026-11-19-XVP-0412").TextContent.ShouldBe(Text("Mine.Following"));
        withButtons.Find("#home-follows-2026-11-19-XVP-0412").ClassList.ShouldContain("mine-tag");
        withButtons.FindAll("p").ShouldBeEmpty();

        var voted = Mark(Sided, "voted-1", sideless: true);
        voted.Find("#home-follows-voted-1").ShouldNotBeNull();
        voted.Find("#home-mine-voted-1 .choice--for").TextContent.ShouldBe(Text("Mine.Side.for"));
        Mark(Followed, "voted-2", sideless: true).Find("#home-mine-voted-2").TextContent.Trim().ShouldBe(Text("Mine.NoSide"));

        var page = Page(panel: false, new Row(Sided, "2026-11-20-XVP-0412", NobodyYet), new Row(Sided, "voted-3"));
        MarkOf(page, "2026-11-20-XVP-0412").Instance.Sideless.ShouldBeFalse("an open bill's row has the buttons");
        MarkOf(page, "voted-3").Instance.Sideless.ShouldBeTrue();
    }

    [Fact]
    public void The_islands_share_the_one_request_and_the_pressed_button_shows_the_members_side()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));

        var page = Page(panel: false,
            new Row(Sided, "2026-11-19-XVP-0412", NobodyYet), new Row(Followed, "2026-11-17-XVP-0533", NobodyYet), new Row(Other, "2026-11-19-XVP-0618"));
        var sidedMark = MarkOf(page, "2026-11-19-XVP-0412");
        var sidedSide = SideOf(page, "2026-11-19-XVP-0412");
        var followedMark = MarkOf(page, "2026-11-17-XVP-0533");
        var followedSide = SideOf(page, "2026-11-17-XVP-0533");
        var otherMark = MarkOf(page, "2026-11-19-XVP-0618");

        sidedMark.Find(".tag").TextContent.ShouldBe(Text("Mine.Following"));
        sidedMark.FindAll(".choice").ShouldBeEmpty("the pressed button says it");
        sidedSide.Find("#home-for-2026-11-19-XVP-0412").GetAttribute("aria-pressed").ShouldBe("true");
        sidedSide.Find("#home-against-2026-11-19-XVP-0412").GetAttribute("aria-pressed").ShouldBe("false");
        sidedSide.Find("#home-for-2026-11-19-XVP-0412 .sides__check").GetAttribute("aria-hidden").ShouldBe("true", "the check mark before the chosen side is decorative");
        sidedSide.FindAll("#home-against-2026-11-19-XVP-0412 .sides__check").ShouldBeEmpty();
        sidedSide.Find(".tl-ask__sides").ClassList.ShouldContain("sides", customMessage: "styled as the bill page's sides");
        sidedSide.FindAll(".tl-ask button").ShouldAllBe(b => !b.HasAttribute("disabled"));
        sidedSide.FindAll("#home-withdraw-2026-11-19-XVP-0412").ShouldBeEmpty("no \"Atsiimti\" (owner, 2026-11-18)");
        // Owner, 2026-11-19: no line under the buttons on taking the side back (a later onboarding is to explain it), only the
        // pressed button's title; and no link to the arguments: the title leads to the bill.
        sidedSide.Find("#home-for-2026-11-19-XVP-0412").GetAttribute("title").ShouldBe("Dar kartą spustelėję tą patį mygtuką atšauksite pasirinkimą.");
        sidedSide.Find("#home-against-2026-11-19-XVP-0412").HasAttribute("title").ShouldBeFalse();
        sidedSide.FindAll(".tl-ask button[aria-describedby]").ShouldBeEmpty();
        sidedSide.Find(".tl-item__side").TextContent.ShouldNotContain("Paspaudę dar kartą");
        sidedSide.FindAll(".tl-item__side a").ShouldBeEmpty("no \"Argumentai ir pozicijos\"");
        followedMark.Find(".mine-tag").TextContent.ShouldBe(Text("Mine.Following"));
        followedMark.Markup.ShouldNotContain(Text("Mine.NoSide"), customMessage: "the two unpressed buttons say it");
        followedSide.FindAll(".tl-ask button").Select(b => b.GetAttribute("aria-pressed")).ShouldBe(["false", "false"]);
        followedSide.FindAll(".sides__check").ShouldBeEmpty("no side yet: both filled, no check mark");

        otherMark.Markup.Trim().ShouldBeEmpty("not the member's bill");
        _bills.Calls.ShouldBe(["GetAsync"], "one request for the whole page");
        ((MyBillsQuery)_bills.Arguments[0][0]!).Numbers.ShouldBe([Sided, Followed, Other], "each bill once, the mark and the side column of a row asking alike");
        page.FindComponents<MyAgendaItem>().Count.ShouldBe(3, "one island a row");
    }

    /// <summary>
    /// A row is one island that carries only its own bill: the islands that start in the same turn (a page's rows) ask in one
    /// request, and each bill's answer is kept, so the rows that start later ("Rodyti daugiau" adds rows in place) ask only for
    /// the bills not asked yet.
    /// </summary>
    [Fact]
    public void The_rows_that_start_together_ask_in_one_request_and_rows_added_later_ask_only_for_their_new_bills()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));

        Page(panel: false, new Row(Followed, "2026-11-19-XVP-0533", NobodyYet), new Row(Sided, "2026-11-19-XVP-0412", NobodyYet), new Row(Other, "2026-11-19-XVP-0618", NobodyYet));

        _bills.Calls.ShouldBe(["GetAsync"]);
        ((MyBillsQuery)_bills.Arguments[0][0]!).Numbers.ShouldBe([Followed, Sided, Other]);

        // Rows added later: a bill already asked about (planned on another day too) is not asked again.
        var added = Page(panel: false, new Row(Sided, "2026-11-26-XVP-0412", NobodyYet), new Row(Beyond, "2026-11-26-XVP-0700", NobodyYet), new Row("XVP-0701", "2026-11-26-XVP-0701", NobodyYet));

        _bills.Calls.ShouldBe(["GetAsync", "GetAsync"]);
        ((MyBillsQuery)_bills.Arguments[1][0]!).Numbers.ShouldBe([Beyond, "XVP-0701"], "only the bills not asked yet");
        SideOf(added, "2026-11-26-XVP-0412").Find("#home-for-2026-11-26-XVP-0412").GetAttribute("aria-pressed").ShouldBe("true", "from the answer kept");
    }

    [Fact]
    public void Rows_that_start_together_beyond_one_requests_limit_ask_side_by_side_each_bill_once()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        var numbers = Enumerable.Range(1, MyBillsQuery.MaxNumbers + 1).Select(i => $"XVP-{i:0000}").ToList();

        Page(panel: false, [.. numbers.Select(n => new Row(n, n, NobodyYet))]);

        _bills.Calls.ShouldBe(["GetAsync", "GetAsync"]);
        _bills.Arguments.Select(a => ((MyBillsQuery)a[0]!).Numbers.Count).ShouldBe([MyBillsQuery.MaxNumbers, 1]);
        _bills.Arguments.SelectMany(a => ((MyBillsQuery)a[0]!).Numbers).ShouldBe(numbers);
    }

    /// <summary>Owner, 2026-12-28 (design 8.7): a row says nothing about numbers while nobody took part; it offers the sides.</summary>
    [Fact]
    public void While_nobody_took_part_the_row_holds_only_the_sides()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));

        var side = Side(Followed, "2026-11-17-XVP-0533");

        side.FindAll(".tl-block").ShouldBeEmpty();
        side.FindAll(".tl-ask button").Count.ShouldBe(2);
        side.FindAll("a").ShouldBeEmpty("the title leads to the bill");
    }

    [Fact]
    public void A_row_whose_copy_says_nobody_but_the_member_has_a_side_reads_the_live_numbers_once_on_start()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _appeals.On("GetRecordAsync", ApiResult<BillRecordResponse>.Ok(Live(Sided, 3, 1)));

        var sided = Side(Sided, "2026-11-19-XVP-0412");

        _appeals.Calls.ShouldBe(["GetRecordAsync"]);
        _appeals.Arguments[0][0].ShouldBe(Sided);
        sided.Find("#home-counts-2026-11-19-XVP-0412").TextContent.ShouldContain("3");
        sided.FindAll("#home-nobody-2026-11-19-XVP-0412").ShouldBeEmpty();

        // No request in any other case: no side of their own, or a copy that already has numbers.
        _appeals.Calls.Clear();
        Side(Followed, "2026-11-17-XVP-0533");
        Side(Sided, "2026-11-20-XVP-0412", record: NobodyYet with { Counts = new SideCountsResponse(5, 4, 2, 2) });
        _appeals.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void One_press_saves_the_side_shows_the_live_numbers_and_the_other_islands_follow_without_a_reload()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.OnEach("GetAsync",
            Answer(consent: true, new MyBillResponse(Sided, "for", true)),
            Answer(consent: true, new MyBillResponse(Sided, "for", true), new MyBillResponse(Other, "for", true)));
        _follows.OnEach("GetMineAsync", Follows(Bill(Sided, plannedIn: 1)), Follows(Bill(Sided, plannedIn: 1), Bill(Other, plannedIn: 2)));
        var page = Page(panel: true, new Row(Other, "2026-11-19-XVP-0618", NobodyYet));
        var panel = page.FindComponent<MyAgendaPanel>();
        var mark = MarkOf(page, "2026-11-19-XVP-0618");
        var side = SideOf(page, "2026-11-19-XVP-0618");
        _bills.Calls.ShouldBe(["GetAsync"], "the panel and the row in one request");
        side.FindAll("#home-counts-2026-11-19-XVP-0618").ShouldBeEmpty("the page's copy before the press: nobody yet");

        side.Find("#home-for-2026-11-19-XVP-0618").Click();

        _appeals.Calls.ShouldBe(["TakePositionAsync", "GetRecordAsync"], "the same request as the bill's page, then its public answer");
        _appeals.Arguments[0][0].ShouldBe(Other);
        ((PositionRequest)_appeals.Arguments[0][1]!).Side.ShouldBe("for");
        _me.Calls.ShouldNotContain("GivePositionConsentAsync");
        side.WaitForAssertion(() => side.Find("#home-for-2026-11-19-XVP-0618").GetAttribute("aria-pressed").ShouldBe("true"));
        side.Find("#home-counts-2026-11-19-XVP-0618").TextContent.ShouldContain("1", customMessage: "the bill's live numbers, the member among them");
        side.FindAll("#home-nobody-2026-11-19-XVP-0618").ShouldBeEmpty();
        side.FindAll("[role=status]").Select(s => s.TextContent.Trim()).ShouldAllBe(s => s.Length == 0, "no line says the bill is followed now: the mark's \"Sekate\" does (owner, 2026-11-19)");
        side.Find(".tl-item__side").TextContent.ShouldNotContain("Paspaudę dar kartą", customMessage: "no line after a press either (owner, 2026-11-19)");
        side.Find("#home-for-2026-11-19-XVP-0618").GetAttribute("title").ShouldBe("Dar kartą spustelėję tą patį mygtuką atšauksite pasirinkimą.");
        mark.WaitForAssertion(() => mark.Find(".tag").TextContent.ShouldBe(Text("Mine.Following")));
        panel.WaitForAssertion(() => panel.FindAll("#my-agenda li").Select(li => li.Id).ShouldBe(["my-agenda-XVP-0412", "my-agenda-XVP-0618"]));
    }

    /// <summary>Design 8.35.3: two pieces of news about one bill (or two days of its agenda) are two rows; what is taken in one shows in both.</summary>
    [Fact]
    public void A_side_taken_in_one_row_shows_with_its_numbers_in_the_bills_other_row_too()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.OnEach("GetAsync", Answer(consent: true), Answer(consent: true, new MyBillResponse(Other, "for", true)));
        var page = Page(panel: false, new Row(Other, "news-planned", NobodyYet), new Row(Other, "news-committee", NobodyYet));
        var other = SideOf(page, "news-committee");
        other.FindAll("#home-counts-news-committee").ShouldBeEmpty();

        SideOf(page, "news-planned").Find("#home-for-news-planned").Click();

        other.WaitForAssertion(() => other.Find("#home-for-news-committee").GetAttribute("aria-pressed").ShouldBe("true"));
        other.WaitForAssertion(() => other.Find("#home-counts-news-committee").TextContent.ShouldContain("1"));
        _appeals.Calls.ShouldBe(["TakePositionAsync", "GetRecordAsync", "GetRecordAsync"], ignoreOrder: true, customMessage: "each row reads the numbers once");
    }

    /// <summary>"Rodyti daugiau" of "Mano veikla" grows the page in place: its rows stay, and still tell each other.</summary>
    [Fact]
    public void After_the_page_grew_in_place_a_side_taken_in_one_row_still_shows_in_the_other()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.OnEach("GetAsync", Answer(consent: true), Answer(consent: true, new MyBillResponse(Other, "for", true)));
        var page = Page(panel: false, new Row(Other, "news-planned", NobodyYet), new Row(Other, "news-committee", NobodyYet));
        var other = SideOf(page, "news-committee");
        Services.GetRequiredService<NavigationManager>().NavigateTo("/mano-veikla?rodyti=40");

        SideOf(page, "news-planned").Find("#home-for-news-planned").Click();

        other.WaitForAssertion(() => other.Find("#home-for-news-committee").GetAttribute("aria-pressed").ShouldBe("true"));
        other.WaitForAssertion(() => other.Find("#home-counts-news-committee").TextContent.ShouldContain("1"));
    }

    /// <summary>Design 8.35.3: a vote's row has no buttons, yet its participants' numbers are those of the bill's other rows.</summary>
    [Fact]
    public async Task The_numbers_of_a_row_without_buttons_follow_a_side_taken_in_another_row()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.OnEach("GetAsync", Answer(consent: true, new MyBillResponse(Other, null, true)), Answer(consent: true, new MyBillResponse(Other, "for", true)));
        var state = Services.GetRequiredService<MyAgendaState>();
        var voted = Render<LiveFigures>(p => p.Add(c => c.Number, Other).Add(c => c.Place, "news-voted").Add(c => c.Record, NobodyYet));
        voted.Markup.Trim().ShouldBeEmpty();
        _bills.Calls.Count.ShouldBe(0, "nothing asked at the start");

        await voted.InvokeAsync(() => state.MineAsync(Other));
        await voted.InvokeAsync(state.RefreshAsync);
        voted.WaitForAssertion(() => voted.Find("#home-counts-news-voted").TextContent.ShouldContain("1"));
        _appeals.Calls.ShouldBe(["GetRecordAsync"]);

        await voted.InvokeAsync(state.RefreshAsync);
        _appeals.Calls.ShouldBe(["GetRecordAsync"], "the side is the same: the numbers are not read again");
    }

    /// <summary>Two sides taken one after the other: the numbers asked for after the first may come after those of the second.</summary>
    [Fact]
    public async Task Numbers_that_come_late_do_not_replace_those_of_a_later_side()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.OnEach("GetAsync", Answer(consent: true, new MyBillResponse(Other, null, true)), Answer(consent: true, new MyBillResponse(Other, "for", true)), Answer(consent: true, new MyBillResponse(Other, "against", true)));
        var (early, late) = (new TaskCompletionSource<ApiResult<BillRecordResponse>>(), new TaskCompletionSource<ApiResult<BillRecordResponse>>());
        var second = Task.FromResult(ApiResult<BillRecordResponse>.Ok(Live(Other, 0, 1)));
        var state = Services.GetRequiredService<MyAgendaState>();
        var planned = Side(Other, "news-committee");
        var voted = Render<LiveFigures>(p => p.Add(c => c.Number, Other).Add(c => c.Place, "news-voted").Add(c => c.Record, NobodyYet));
        _appeals.OnEachTask("GetRecordAsync", early.Task, late.Task, second, second);

        await voted.InvokeAsync(state.RefreshAsync);
        voted.WaitForAssertion(() => _appeals.Calls.CountOf("GetRecordAsync").ShouldBe(2, "each row asked"));
        await voted.InvokeAsync(state.RefreshAsync);
        voted.WaitForAssertion(() => voted.Find("#home-counts-news-voted").TextContent.ShouldContain("1 prieš"));
        planned.WaitForAssertion(() => planned.Find("#home-counts-news-committee").TextContent.ShouldContain("1 prieš"));

        early.SetResult(ApiResult<BillRecordResponse>.Ok(Live(Other, 1, 0)));
        late.SetResult(ApiResult<BillRecordResponse>.Ok(Live(Other, 1, 0)));
        Settle();
        voted.Find("#home-counts-news-voted").TextContent.ShouldContain("1 prieš");
        planned.Find("#home-counts-news-committee").TextContent.ShouldContain("1 prieš");
    }

    [Fact]
    public void The_other_button_changes_the_side_and_the_pressed_one_takes_it_back()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.OnEach("GetAsync",
            Answer(consent: true, new MyBillResponse(Sided, "for", true)),
            Answer(consent: true, new MyBillResponse(Sided, "against", true)),
            Answer(consent: true, new MyBillResponse(Sided, null, true)));
        _appeals.OnEach("GetRecordAsync", ApiResult<BillRecordResponse>.Ok(Live(Sided, 1, 0)), ApiResult<BillRecordResponse>.Ok(Live(Sided, 0, 1)), ApiResult<BillRecordResponse>.Ok(Live(Sided, 0, 0)));
        var side = Side(Sided, "2026-11-19-XVP-0412");
        _appeals.Calls.ShouldBe(["GetRecordAsync"], "the page's copy says nobody, the member has a side: the live numbers once");
        _appeals.Calls.Clear();

        // The second click of a double click on the pressed side does nothing (owner, 2026-11-18).
        side.Find("#home-for-2026-11-19-XVP-0412").Click(new MouseEventArgs { Detail = 2 });
        _appeals.Calls.ShouldBeEmpty("a double click's second press takes nothing back");

        side.Find("#home-against-2026-11-19-XVP-0412").Click();
        side.WaitForAssertion(() => side.Find("#home-against-2026-11-19-XVP-0412").GetAttribute("aria-pressed").ShouldBe("true"));
        side.Find("#home-for-2026-11-19-XVP-0412").GetAttribute("aria-pressed").ShouldBe("false");
        side.Find("[role=status]").TextContent.Trim().ShouldBeEmpty("already followed: nothing new to say");

        side.Find("#home-against-2026-11-19-XVP-0412").Click();
        _appeals.Calls.ShouldBe(["TakePositionAsync", "GetRecordAsync", "ClearPositionAsync", "GetRecordAsync"]);
        _appeals.Arguments.Select(a => a.ElementAtOrDefault(1)).OfType<PositionRequest>().Last().Side.ShouldBe("against", "the side being taken back is named: the server changes nothing if it is no longer the member's");
        side.WaitForAssertion(() => side.FindAll(".tl-ask button").Select(b => b.GetAttribute("aria-pressed")).ShouldBe(["false", "false"]));
        side.FindAll(".tl-ask button[title]").ShouldBeEmpty();
        side.FindAll("#home-counts-2026-11-19-XVP-0412").ShouldBeEmpty("the live answer: nobody now");
        side.FindAll("#home-nobody-2026-11-19-XVP-0412").ShouldBeEmpty("beside the sides it is not said");
    }

    [Fact]
    public void A_first_side_asks_for_the_consent_and_saves_nothing_before_it()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _bills.OnEach("GetAsync", Answer(consent: false), Answer(consent: true, new MyBillResponse(Other, "against", true)));
        var side = Side(Other, "2026-11-19-XVP-0618");

        side.Find("#home-against-2026-11-19-XVP-0618").Click();

        var consent = side.Find("#home-2026-11-19-XVP-0618-consent");
        consent.QuerySelector("#home-2026-11-19-XVP-0618-consent-title")!.TextContent.ShouldBe(Text("Consent.Title"));
        consent.TextContent.ShouldContain(Text("Consent.Short"));
        side.Find("#home-2026-11-19-XVP-0618-consent-submit").HasAttribute("disabled").ShouldBeTrue("not before the box is checked");
        _appeals.Calls.ShouldBeEmpty("nothing is saved before the consent");
        _me.Calls.ShouldNotContain("GivePositionConsentAsync");

        // "Atšaukti" leaves the row as it was.
        side.Find("#home-2026-11-19-XVP-0618-consent-cancel").Click();
        side.FindAll("#home-2026-11-19-XVP-0618-consent").ShouldBeEmpty();
        side.FindAll(".tl-ask button").Select(b => b.GetAttribute("aria-pressed")).ShouldBe(["false", "false"]);
        _appeals.Calls.ShouldBeEmpty();

        side.Find("#home-against-2026-11-19-XVP-0618").Click();
        side.Find("#home-2026-11-19-XVP-0618-consent-check").Change(true);
        side.Find("#home-2026-11-19-XVP-0618-consent-submit").TextContent.ShouldBe(Text("Consent.Submit.against"));
        side.Find("#home-2026-11-19-XVP-0618-consent-submit").Click();

        _me.Calls.ShouldContain("GivePositionConsentAsync");
        ((PositionConsentRequest)_me.Arguments[_me.Calls.IndexOf("GivePositionConsentAsync")][0]!).TextVersion.ShouldBe(PositionConsentText.Version);
        _appeals.Calls.ShouldBe(["TakePositionAsync", "GetRecordAsync"]);
        side.WaitForAssertion(() => side.Find("#home-against-2026-11-19-XVP-0618").GetAttribute("aria-pressed").ShouldBe("true"));
        side.FindAll("#home-2026-11-19-XVP-0618-consent").ShouldBeEmpty();
    }

    [Fact]
    public void A_side_the_server_refuses_for_a_missing_consent_asks_for_it_again()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _appeals.On("TakePositionAsync", ApiResult.Fail(new ApiProblem { Status = 409, Code = "consent.required", Detail = "Reikia sutikimo." }));
        var side = Side(Other, "2026-11-19-XVP-0618");

        side.Find("#home-for-2026-11-19-XVP-0618").Click();

        side.Find("#home-2026-11-19-XVP-0618-consent").ShouldNotBeNull("the consent was withdrawn elsewhere: asked again");
        side.FindAll("[role=alert]").ShouldBeEmpty();
        _appeals.Calls.ShouldBe(["TakePositionAsync"]);
    }

    [Fact]
    public void A_refusal_shows_in_the_row()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _appeals.On("TakePositionAsync", ApiResult.Fail(new ApiProblem { Status = 409, Code = "record.closed", Detail = "Projektas jau uždarytas." }));
        var side = Side(Other, "2026-11-19-XVP-0618");

        side.Find("#home-for-2026-11-19-XVP-0618").Click();

        side.Find("[role=alert]").TextContent.ShouldBe("Projektas jau uždarytas.");
        side.Find("#home-for-2026-11-19-XVP-0618").GetAttribute("aria-pressed").ShouldBe("false");
    }

    /// <summary>
    /// Owner, 2026-12-28 (design 8.7): both sides on one line, a number and its word kept together and the "·" at a part's end; the
    /// participants, the threshold and the summary are on the bill's page.
    /// </summary>
    [Fact]
    public void A_rows_numbers_are_the_two_sides_and_the_line_breaks_only_between_its_parts()
    {
        var record = new AgendaRecordResponse(null, "open", new SideCountsResponse(6800, 6195, 4280, 3917), new ThresholdResponse(10000, "default", null, 11080, true, false));

        var figures = Render<RecordFigures>(p => p.Add(c => c.Record, record).Add(c => c.Id, "2026-11-19-XVP-0412"));

        figures.FindAll("#home-counts-2026-11-19-XVP-0412 > .nowrap").Select(e => Flat(e.TextContent)).ShouldBe([Flat(Display.Number(6800) + " už ·"), Flat(Display.Number(4280) + " prieš")]);
        Flat(figures.Find(".tl-block > .num").TextContent).ShouldBe(Flat($"{Display.Number(6800)} už · {Display.Number(4280)} prieš"), "no participants, threshold or count for older accounts");
        figures.FindAll(".splitbar").ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(1, "1 argumentas")]
    [InlineData(3, "3 argumentai")]
    [InlineData(20, "20 argumentų")]
    public void The_bills_list_adds_the_number_of_arguments_after_the_sides(int arguments, string words)
    {
        var record = new AgendaRecordResponse(null, "open", new SideCountsResponse(5, 5, 2, 2), new ThresholdResponse(100, "default", null, 7, false, false)) { Arguments = arguments };

        Flat(Render<RecordFigures>(p => p.Add(c => c.Record, record)).Find(".small.num").TextContent).ShouldBe("5 už · 2 prieš · " + words);

        Render<RecordFigures>(p => p.Add(c => c.Record, record with { Arguments = null })).Markup.ShouldNotContain("argument");
        Render<RecordFigures>(p => p.Add(c => c.Record, record with { Arguments = 0 })).Markup.ShouldNotContain("argument");
    }

    /// <summary>Owner, 2026-12-29: a bill may have arguments and no side; its row says so, without zeros or a bar.</summary>
    [Fact]
    public void The_bills_list_shows_the_arguments_of_a_bill_nobody_has_a_side_on()
    {
        var record = new AgendaRecordResponse(null, "open", new SideCountsResponse(0, 0, 0, 0), new ThresholdResponse(100, "default", null, 0, false, false)) { Arguments = 2 };

        var figures = Render<RecordFigures>(p => p.Add(c => c.Record, record));

        Flat(figures.Find(".tl-block > .num").TextContent).ShouldBe("2 argumentai");
        figures.FindAll(".splitbar").ShouldBeEmpty();
        Render<RecordFigures>(p => p.Add(c => c.Record, record with { Arguments = 0 })).Markup.Trim().ShouldBeEmpty();
    }

    [Fact]
    public void The_member_island_keeps_the_arguments_part_after_a_side_is_taken()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _appeals.On("GetRecordAsync", ApiResult<BillRecordResponse>.Ok(Live(Other, 7, 3)));
        var side = Side(Other, "2026-11-19-XVP-0618",
            record: new AgendaRecordResponse(Guid.CreateVersion7(), "open", new SideCountsResponse(1, 0, 1, 0), new ThresholdResponse(1000, "default", null, 2, false, false)) { Arguments = 4 });
        Flat(side.Find("#home-counts-2026-11-19-XVP-0618").TextContent).ShouldBe("1 už · 1 prieš · 4 argumentai", "the page's copy");

        side.Find("#home-for-2026-11-19-XVP-0618").Click();

        side.WaitForAssertion(() => Flat(side.Find("#home-counts-2026-11-19-XVP-0618").TextContent).ShouldBe("7 už · 3 prieš · 4 argumentai", "the live numbers keep the list's count of arguments"));
    }

    /// <summary>Owner, 2026-11-23: the block says whose numbers it has; owner, 2026-12-30: in every row; owner, 2026-12-28: no numbers, no block.</summary>
    [Fact]
    public void The_participants_figures_always_carry_the_word_Dalyviai_and_nobody_leaves_nothing()
    {
        var record = new AgendaRecordResponse(null, "open", new SideCountsResponse(5, 5, 2, 2), new ThresholdResponse(10000, "default", null, 7, false, false));

        Render<RecordFigures>(p => p.Add(c => c.Record, record)).Find(".tl-block > .label").TextContent.ShouldBe("Dalyviai");
        foreach (var status in new[] { "open", "closed" })
        {
            Render<RecordFigures>(p => p.Add(c => c.Record, record with { Status = status, Counts = new SideCountsResponse(0, 0, 0, 0) })).Markup.Trim().ShouldBeEmpty(status);
        }
    }

    /// <summary>
    /// Owner, 2026-11-28: a side taken on the bill's page, then Back to the list, showed the list's buttons as they were, and a
    /// press there sent the old side. Enhanced navigation keeps the browser's app, and with it this state, from page to page:
    /// another page reads the member's sides again; a fragment of the same page does not.
    /// </summary>
    [Fact]
    public async Task Another_page_reads_the_members_sides_again_and_a_fragment_does_not()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/projektai");
        Side(Sided, "XVP-0412").WaitForAssertion(() => _bills.Calls.ShouldBe(["GetAsync"]));

        navigation.NavigateTo("/projektai#sort");
        await Renderer.Dispatcher.InvokeAsync(() => Services.GetRequiredService<MyAgendaState>().MineAsync(Sided));
        _bills.Calls.ShouldBe(["GetAsync"], "the same page keeps its answer");

        // On the bill's page the member changes to "prieš", then goes back to the list.
        navigation.NavigateTo("/seimas/XVP-0412");
        _bills.On("GetAsync", Answer(consent: true, new MyBillResponse(Sided, "against", true)));
        navigation.NavigateTo("/projektai");

        var back = Side(Sided, "XVP-0412-back");
        back.WaitForAssertion(() => back.Find("#home-against-XVP-0412-back").GetAttribute("aria-pressed").ShouldBe("true"));
        back.Find("#home-for-XVP-0412-back").GetAttribute("aria-pressed").ShouldBe("false");
        _bills.Calls.ShouldBe(["GetAsync", "GetAsync"]);
    }

    /// <summary>Owner, 2026-11-28: the bill's page, opened again after a side changed elsewhere, reads the person's side again.</summary>
    [Fact]
    public async Task The_bills_page_opened_again_reads_the_persons_side_again()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        var state = Services.GetRequiredService<MyBillState>();
        _appeals.On("GetMineAsync", ApiResult<MyBillRecordResponse>.Ok(new MyBillRecordResponse("for", [], null, [], null, true)));
        navigation.NavigateTo("/seimas/XVP-0412");
        await state.MineAsync(Sided);
        await state.MineAsync(Sided);
        _appeals.Calls.CountOf("GetMineAsync").ShouldBe(1, "the page's islands share one answer");

        navigation.NavigateTo("/projektai");
        navigation.NavigateTo("/seimas/XVP-0412");
        await state.MineAsync(Sided);
        _appeals.Calls.CountOf("GetMineAsync").ShouldBe(2);
    }

    /// <summary>The text with every run of white space (the numbers' own spaces included) as one space.</summary>
    private static string Flat(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
    /// <summary>
    /// One lost or timed-out read of the member's own answer, which every island of the timeline awaits: none of them fails
    /// (the page's error bar), each stays as for a member with no answer yet, and the next read asks again.
    /// </summary>
    [Theory]
    [InlineData("unreachable")]
    [InlineData("timed out")]
    public async Task One_failed_shared_read_fails_no_island_and_the_next_read_asks_again(string failure)
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        var read = new TaskCompletionSource<ApiResult<MyBillsResponse>>();
        _bills.OnEachTask("GetAsync", read.Task,
            Task.FromResult(Answer(consent: true, new MyBillResponse(Followed, null, true), new MyBillResponse(Sided, "for", true))));
        var page = Page(panel: true, new Row(Sided, "2026-11-19-XVP-0412", NobodyYet));
        var mark = MarkOf(page, "2026-11-19-XVP-0412");
        var side = SideOf(page, "2026-11-19-XVP-0412");
        var panel = page.FindComponent<MyAgendaPanel>();

        await side.InvokeAsync(() => ApiFake.Fail(read, failure));

        mark.WaitForAssertion(() => mark.Markup.Trim().ShouldBeEmpty());
        side.WaitForAssertion(() => side.FindAll(".tl-ask__sides[aria-busy]").ShouldBeEmpty("no longer waiting"));
        side.Find("#home-for-2026-11-19-XVP-0412").HasAttribute("disabled").ShouldBeTrue("no answer, no press");
        side.Find("#home-for-2026-11-19-XVP-0412").GetAttribute("aria-pressed").ShouldBe("false");
        panel.WaitForAssertion(() => panel.Find("#my-agenda-failed").ShouldNotBeNull());
        _bills.Calls.ShouldBe(["GetAsync"], "the islands awaited the one read");

        await side.InvokeAsync(() => Services.GetRequiredService<MyAgendaState>().RefreshAsync());

        mark.WaitForAssertion(() => mark.Find(".mine-tag").TextContent.ShouldBe(Text("Mine.Following")));
        side.WaitForAssertion(() => side.Find("#home-for-2026-11-19-XVP-0412").GetAttribute("aria-pressed").ShouldBe("true"));
        _bills.Calls.ShouldBe(["GetAsync", "GetAsync"]);
    }
}
