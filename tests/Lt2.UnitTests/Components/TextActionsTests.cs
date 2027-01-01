using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Agenda;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Agenda;
using Lt2.Web.Client.Comments;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.35.3: the row of actions under a text in "Mano veikla". It asks nothing until something is pressed, and marks, agrees and
/// opens the comments by the rules of the bill's page.
/// </summary>
public sealed class TextActionsTests : BunitContext
{
    private const string Bill = "XVP-0412";
    private const string Place = "news-argument-1";
    private static readonly Guid Argument = Guid.Parse("0193a1b2-0000-7000-8000-0000000000a1");
    private static readonly Guid Comment = Guid.Parse("0193a1b2-0000-7000-8000-0000000000b1");
    private static readonly Guid Another = Guid.CreateVersion7();

    private readonly ApiFake _comments;
    private readonly ApiFake _appeals;
    private readonly ApiFake _me;
    private readonly ApiFake _bills;

    public TextActionsTests()
    {
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        (_comments, _) = CommentFakes.Add(Services);
        _me = MeFakes.Add(Services);
        var appeals = DispatchProxy.Create<IAppealsApi, ApiFake>();
        _appeals = (ApiFake)(object)appeals;
        Services.AddSingleton(appeals);
        Services.AddSingleton(DispatchProxy.Create<IModerationApi, ApiFake>());
        var bills = DispatchProxy.Create<IMyBillsApi, ApiFake>();
        _bills = (ApiFake)(object)bills;
        Services.AddSingleton(bills);
        Services.AddSingleton(DispatchProxy.Create<IFollowsApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<Lt2.Api.Contracts.Parliament.IParliamentApi, ApiFake>());
        JSInterop.Mode = JSRuntimeMode.Loose;
        AddAuthorization().SetAuthorized("ruta.mockute@pavyzdys.test");
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _appeals.On("EndorseAsync", ApiResult.Ok());
        _appeals.On("RemoveEndorsementAsync", ApiResult.Ok());
        _comments.On("AgreeAsync", ApiResult.Ok());
        _appeals.On("GetRulesAsync", ApiResult<AppealRulesResponse>.Ok(new AppealRulesResponse(100, 100, 2000, 0, 0, 1500)));
        _comments.On("RemoveAgreementAsync", ApiResult.Ok());
    }

    private static ApiResult<MyBillRecordResponse> Mine(string? side, bool marked, bool counted) => ApiResult<MyBillRecordResponse>.Ok(
        new MyBillRecordResponse(side, marked ? [Argument] : [], null, [], null, true) { Uncounted = marked && !counted ? [Argument] : [] });

    private static ApiResult<MyCommentsResponse> MyComments(bool agreedBefore, bool agreed) => ApiResult<MyCommentsResponse>.Ok(
        new MyCommentsResponse(agreedBefore, false, false, [], [], agreed ? [Comment] : [], [], 0, new Dictionary<Guid, int>()));

    /// <summary>The comment of a comment's row, and another one that the given people agreed with.</summary>
    private static ApiResult<CommentThreadResponse> Thread(params string[] names) => ApiResult<CommentThreadResponse>.Ok(new CommentThreadResponse(
        "reason", Argument, Bill, 2, true, true, [Said(Comment), Said(Another, names)]));

    private static CommentResponse Said(Guid id, params string[] names) => new(
        id, new CommentAuthorResponse("person", "Tomas", null, null, null), "O kaip bus?", DateTimeOffset.UnixEpoch, names.Select(n => new CommentAgreerResponse(n)).ToList());

    private static ApiResult<MyBillsResponse> Sides(string? side) => ApiResult<MyBillsResponse>.Ok(new MyBillsResponse([new MyBillResponse(Bill, side, true)], true));

    private IRenderedComponent<TextActions> OnArgument(int marks, TextActions.OwnMark? own, string side = "for") => Render<TextActions>(p => p
        .Add(c => c.Place, Place).Add(c => c.Number, Bill).Add(c => c.Kind, "reason").Add(c => c.TargetId, Argument).Add(c => c.Count, 2)
        .Add(c => c.MarkOn, Argument).Add(c => c.Marks, marks).Add(c => c.Own, own).Add(c => c.Side, side));

    private IRenderedComponent<TextActions> OnComment(int marks, TextActions.OwnMark? own) => Render<TextActions>(p => p
        .Add(c => c.Place, Place).Add(c => c.Number, Bill).Add(c => c.Kind, "reason").Add(c => c.TargetId, Argument).Add(c => c.Count, 2)
        .Add(c => c.MarkOn, Comment).Add(c => c.OnComment, true).Add(c => c.Marks, marks).Add(c => c.Own, own));

    private static string Words(IRenderedComponent<TextActions> row) => row.Find($"#{Place}-mark").TextContent.Trim();

    private static string? Pressed(IRenderedComponent<TextActions> row) => row.Find($"#{Place}-mark").GetAttribute("aria-pressed");

    [Fact]
    public void Nothing_is_asked_of_the_server_until_something_is_pressed()
    {
        var row = OnArgument(12, new(false, false, "for"));
        Words(row).ShouldBe("Man svarbu · 12");
        Pressed(row).ShouldBe("false");
        row.Find(".discuss > summary").TextContent.ShouldBe("Komentarai (2)");
        _appeals.Calls.Count.ShouldBe(0);
        _comments.Calls.Count.ShouldBe(0);
        _me.Calls.Count.ShouldBe(0);
    }

    [Fact]
    public void Man_svarbu_is_given_and_taken_back_in_place_and_counted()
    {
        _appeals.OnEach("GetMineAsync", Mine("for", true, true), Mine("for", false, true));
        var row = OnArgument(12, new(false, false, "for"));

        row.Find($"#{Place}-mark").Click();
        Words(row).ShouldBe("Man svarbu · 13");
        Pressed(row).ShouldBe("true");
        row.FindAll(".mark-note").ShouldBeEmpty();

        row.Find($"#{Place}-mark").Click();
        Words(row).ShouldBe("Man svarbu · 12");
        Pressed(row).ShouldBe("false");
        _appeals.Calls.ShouldContain("RemoveEndorsementAsync");
    }

    [Fact]
    public void A_mark_on_the_other_sides_argument_is_pressed_and_not_counted_and_says_why()
    {
        _appeals.On("GetMineAsync", Mine("against", true, false));
        var row = OnArgument(12, new(false, false, "against"));
        row.Find($"#{Place}-mark").Click();
        Words(row).ShouldBe("Man svarbu · 12");
        Pressed(row).ShouldBe("true");
        row.Find($"#{Place}-mark-note").TextContent.ShouldBe("Jūsų palaikymas neskaičiuojamas: prašote balsuoti prieš.");

        // The same said by the server with the page, without a side of one's own.
        OnArgument(3, new(true, false, null)).Find(".mark-note").TextContent.ShouldBe("Jūsų palaikymas bus skaičiuojamas, kai prašysite balsuoti už.");
    }

    [Fact]
    public void Without_the_positions_consent_the_press_asks_for_it_and_then_marks()
    {
        _me.On("GivePositionConsentAsync", ApiResult.Ok());
        _appeals.On("GetMineAsync", Mine(null, true, false));
        _appeals.OnEach("EndorseAsync", ApiResult.Fail(new ApiProblem { Status = 403, Code = "consent.required" }), ApiResult.Ok());
        var row = OnArgument(0, new(false, false, null));
        row.Find($"#{Place}-mark").Click();
        Pressed(row).ShouldBe("false");

        row.Find($"#{Place}-consent-check").Change(true);
        row.Find($"#{Place}-consent-submit").Click();
        row.WaitForAssertion(() => Pressed(row).ShouldBe("true"));
        row.FindAll($"#{Place}-consent-check").ShouldBeEmpty();
        _appeals.Calls.CountOf("EndorseAsync").ShouldBe(2);
    }

    [Fact]
    public void Who_takes_no_part_gets_the_number_alone_and_nothing_while_there_is_none()
    {
        var row = OnArgument(12, null);
        row.Find($"#{Place}-mark").TagName.ShouldBe("SPAN");
        Words(row).ShouldBe("Man svarbu · 12");
        OnArgument(0, null).FindAll($"#{Place}-mark").ShouldBeEmpty();

        // A position and an answer take no mark, only comments.
        var statement = Render<TextActions>(p => p.Add(c => c.Place, Place).Add(c => c.Number, Bill).Add(c => c.Kind, "statement").Add(c => c.TargetId, Argument));
        statement.FindAll(".mark").ShouldBeEmpty();
        statement.Find(".discuss > summary").TextContent.ShouldBe("Komentarai");
    }

    /// <summary>The page's rows share one answer about the member's sides (MyAgendaState): a side taken in any of them decides what counts.</summary>
    [Fact]
    public async Task A_mark_counts_as_soon_as_its_side_is_taken_in_another_row_and_no_request_of_its_own_is_made()
    {
        _bills.OnEach("GetAsync", Sides(null), Sides("for"), Sides("against"));
        var agenda = Services.GetRequiredService<MyAgendaState>();
        await agenda.MineAsync(Bill);
        var row = OnArgument(12, new(true, false, null));
        row.Find(".mark-note").TextContent.ShouldBe("Jūsų palaikymas bus skaičiuojamas, kai prašysite balsuoti už.");

        await row.InvokeAsync(agenda.RefreshAsync);
        row.WaitForAssertion(() => Words(row).ShouldBe("Man svarbu · 13"));
        row.FindAll(".mark-note").ShouldBeEmpty();

        await row.InvokeAsync(agenda.RefreshAsync);
        row.WaitForAssertion(() => Words(row).ShouldBe("Man svarbu · 12"));
        row.Find(".mark-note").TextContent.ShouldBe("Jūsų palaikymas neskaičiuojamas: prašote balsuoti prieš.");
        _bills.Calls.Count.ShouldBe(3, "the shared answer's reads alone");
        _appeals.Calls.Count.ShouldBe(0);
    }

    [Fact]
    public void The_first_Sutinku_says_that_the_name_will_be_seen()
    {
        _comments.OnEach("GetMineAsync", MyComments(false, false), MyComments(true, true));
        var row = OnComment(0, new(false, false, null));
        Words(row).ShouldBe("Sutinku");

        row.Find($"#{Place}-mark").Click();
        _comments.Calls.ShouldNotContain("AgreeAsync");
        row.Find($"#{Place}-confirm").TextContent.ShouldContain("Jūsų vardas bus matomas prie šio komentaro.");
        row.Find($"#{Place}-confirm-yes").Click();
        row.WaitForAssertion(() => Words(row).ShouldBe("Sutinku · 1"));
        Pressed(row).ShouldBe("true");
        row.FindAll($"#{Place}-confirm").ShouldBeEmpty();
    }

    /// <summary>Whether the name would become public for the first time is not known: nothing is sent.</summary>
    [Fact]
    public void Without_the_members_own_answer_Sutinku_says_so_and_publishes_nothing()
    {
        _comments.On("GetMineAsync", ApiResult<MyCommentsResponse>.Fail(new ApiProblem { Status = 503, Code = "x" }));
        var row = OnComment(0, new(false, false, null));
        row.Find($"#{Place}-mark").Click();
        _comments.Calls.ShouldNotContain("AgreeAsync");
        Pressed(row).ShouldBe("false");
        row.Markup.ShouldContain("Nepavyko susisiekti");
    }

    [Fact]
    public void Under_a_comments_row_the_discussion_holds_the_others_and_follows_what_is_done_elsewhere()
    {
        _comments.On("GetMineAsync", MyComments(true, false));
        _comments.OnEach("GetThreadAsync", Thread(), Thread("Rūta Mockutė"));
        var row = OnComment(4, new(false, false, null));
        row.Find(".discuss > summary").TextContent.ShouldBe("Komentarai (1)", "without the one above it");
        row.Find("details.discuss").TriggerEvent("ontoggle", new EventArgs());
        row.WaitForAssertion(() => row.FindAll("li.comment").Count.ShouldBe(1));
        row.Find("li.comment").Id.ShouldBe($"{Place}-comment-{Another:N}", "its id is the row's: one discussion may stand in several rows");
        row.FindAll(".comment__agreed").ShouldBeEmpty();

        row.InvokeAsync(() => Services.GetRequiredService<CommentState>().Forget(Bill));
        row.WaitForAssertion(() => row.Find(".comment__agreed").TextContent.ShouldContain("Rūta Mockutė"));
    }

    [Fact]
    public void Where_nobody_commented_the_box_opens_at_once()
    {
        _comments.On("GetMineAsync", MyComments(true, false));
        _comments.On("GetThreadAsync", ApiResult<CommentThreadResponse>.Ok(new CommentThreadResponse("reason", Argument, Bill, 0, true, true, [])));
        var row = OnArgument(0, new(false, false, null));
        row.Find("details.discuss").TriggerEvent("ontoggle", new EventArgs());
        row.WaitForAssertion(() => row.FindAll("textarea").Count.ShouldBe(1));
        row.FindAll("[id^=comments-none]").ShouldBeEmpty();

        // The person's own presses move the cursor: to "Komentuoti" when the box closes, into the box when it opens, to what was written.
        row.Find("form button[type=button]").Click();
        row.WaitForAssertion(() => JSInterop.VerifyFocusAsyncInvoke());
        row.Find("[id^=comments-write]").Click();
        row.WaitForAssertion(() => JSInterop.VerifyFocusAsyncInvoke(2));
    }

    [Fact]
    public void Who_may_not_write_reads_that_there_are_no_comments()
    {
        _comments.On("GetMineAsync", ApiResult<MyCommentsResponse>.Ok(new MyCommentsResponse(false, false, true, [], [], [], [], 0, new Dictionary<Guid, int>())));
        _comments.On("GetThreadAsync", ApiResult<CommentThreadResponse>.Ok(new CommentThreadResponse("reason", Argument, Bill, 0, true, true, [])));
        var row = OnArgument(0, null);
        row.Find("details.discuss").TriggerEvent("ontoggle", new EventArgs());
        row.WaitForAssertion(() => row.Find("[id^=comments-none]").TextContent.ShouldBe("Komentarų dar nėra."));
        row.FindAll("textarea").ShouldBeEmpty();
    }

    [Fact]
    public void Before_the_island_runs_nothing_can_be_pressed()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        var row = OnArgument(12, new(true, true, "for"));
        row.Find($"#{Place}-mark").HasAttribute("disabled").ShouldBeTrue();
        Pressed(row).ShouldBe("true", "the page is the member's own, so it says their mark at once");
    }
}
