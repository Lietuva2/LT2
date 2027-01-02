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
/// Design 8.35.3: the row of actions under a text in "Veikla". It asks nothing until something is pressed, and marks, agrees and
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

    private static ApiResult<MyCommentsResponse> MyComments(bool agreed) => ApiResult<MyCommentsResponse>.Ok(
        new MyCommentsResponse(false, false, [], [], agreed ? [Comment] : [], [], 0, new Dictionary<Guid, int>()));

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
        _comments.On("GetMineAsync", MyComments(true));
        _comments.OnEach("AgreeAsync", NameUnconfirmed, ApiResult.Ok());
        var row = OnComment(0, new(false, false, null));
        Words(row).ShouldBe("Sutinku");

        row.Find($"#{Place}-mark").Click();
        Pressed(row).ShouldBe("false");
        row.Find($"#{Place}-confirm").TextContent.ShouldContain("Jūsų vardas bus matomas prie šio komentaro.");
        row.Find($"#{Place}-confirm-yes").Click();
        row.WaitForAssertion(() => Words(row).ShouldBe("Sutinku · 1"));
        Pressed(row).ShouldBe("true");
        row.FindAll($"#{Place}-confirm").ShouldBeEmpty();
        NamesShown().ShouldBe([false, true]);
    }

    private const string OtherBill = "XVP-0618";

    private static ApiResult NameUnconfirmed => ApiResult.Fail(new ApiProblem { Status = 409, Code = "agreement.name-unconfirmed" });

    private bool[] NamesShown() => _comments.Arguments.Select(a => a.OfType<AgreementRequest>().SingleOrDefault()).OfType<AgreementRequest>().Select(r => r.NameShown).ToArray();

    private IRenderedComponent<TextActions> OnOtherBill() => Render<TextActions>(p => p
        .Add(c => c.Place, "news-comment-2").Add(c => c.Number, OtherBill).Add(c => c.Kind, "reason").Add(c => c.TargetId, Argument).Add(c => c.Count, 2)
        .Add(c => c.MarkOn, Comment).Add(c => c.OnComment, true).Add(c => c.Marks, 0).Add(c => c.Own, new(false, false, null)));

    /// <summary>
    /// The one being taken back may be the person's only one: a press elsewhere, on the row's button or in its discussion, is sent after it,
    /// and the server's refusal asks about the name.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_press_while_Sutinku_is_taken_back_on_another_bill_waits_for_it_and_then_asks(bool inDiscussion)
    {
        var withdrawal = new TaskCompletionSource<ApiResult>();
        _comments.OnTask("RemoveAgreementAsync", withdrawal.Task);
        _comments.On("AgreeAsync", NameUnconfirmed);
        _comments.On("GetMineAsync", MyComments(false));
        _comments.On("GetThreadAsync", Thread());
        var one = OnComment(1, new(true, true, null));
        var other = OnOtherBill();
        var (button, confirm) = ("#news-comment-2-mark", "#news-comment-2-confirm");
        if (inDiscussion)
        {
            other.Find("details.discuss").TriggerEvent("ontoggle", new EventArgs());
            (button, confirm) = ($"#news-comment-2-comment-{Another:N}-agree", $"#news-comment-2-comment-{Another:N}-confirm");
            other.WaitForAssertion(() => other.FindAll(button).Count.ShouldBe(1));
        }

        one.Find($"#{Place}-mark").Click();
        other.Find(button).Click();
        _comments.Calls.ShouldNotContain("AgreeAsync", "nothing is sent before the other is taken back");

        withdrawal.SetResult(ApiResult.Ok());
        other.WaitForAssertion(() => other.FindAll(confirm).Count.ShouldBe(1));
        other.FindAll(confirm + " button")[1].Click();
        other.WaitForAssertion(() => other.FindAll(confirm).ShouldBeEmpty());
        NamesShown().ShouldBe([false], "cancelled: the only request was the one the server refused");
    }

    [Fact]
    public async Task An_answer_asked_before_an_action_and_given_after_it_is_asked_again()
    {
        var late = new TaskCompletionSource<ApiResult<MyCommentsResponse>>();
        _comments.OnEachTask("GetMineAsync", late.Task, Task.FromResult(MyComments(false)));
        var state = Services.GetRequiredService<CommentState>();
        var asked = state.MineAsync(OtherBill);
        state.Forget(OtherBill);
        late.SetResult(MyComments(true));
        (await asked)!.Agreed.ShouldBeEmpty();
    }

    /// <summary>"Rodyti daugiau komentarų" counts what the discussion shows: the comment above it is not one of those.</summary>
    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    public void The_comment_above_its_discussion_is_not_counted_among_those_to_show(int count)
    {
        CommentResponse Nth(int n) => Said(n == 11 ? Comment : Guid.Parse($"0193a1b2-0000-7000-8000-0000000002{n:D2}"));
        _comments.On("GetMineAsync", MyComments(false));
        _comments.OnEach("GetThreadAsync",
            ApiResult<CommentThreadResponse>.Ok(new("reason", Argument, Bill, count, true, true, Enumerable.Range(1, 10).Select(Nth).ToList(), null, "10")),
            ApiResult<CommentThreadResponse>.Ok(new("reason", Argument, Bill, count, true, true, Enumerable.Range(1, count).Select(Nth).ToList())));
        var row = Render<TextActions>(p => p
            .Add(c => c.Place, Place).Add(c => c.Number, Bill).Add(c => c.Kind, "reason").Add(c => c.TargetId, Argument).Add(c => c.Count, count)
            .Add(c => c.MarkOn, Comment).Add(c => c.OnComment, true).Add(c => c.Own, new(false, false, null)));
        row.Find("details.discuss").TriggerEvent("ontoggle", new EventArgs());
        row.WaitForAssertion(() => row.FindAll("li.comment").Count.ShouldBe(10));
        if (count == 11)
        {
            row.FindAll(".show-more__link").ShouldBeEmpty("all ten others are shown");
            return;
        }

        row.Find("[id^=comments-shown]").TextContent.ShouldBe("Rodoma 10 iš 11");
        row.Find(".show-more__link").Click();
        row.WaitForAssertion(() => row.FindAll("li.comment").Count.ShouldBe(11));
        row.Find($"#{Place}-comment-{Nth(12).Id:N}").GetAttribute("tabindex").ShouldBe("-1", "the one added takes the focus");
        row.WaitForAssertion(() => JSInterop.VerifyFocusAsyncInvoke());
        row.FindAll(".show-more__link").ShouldBeEmpty();
    }

    /// <summary>A comment may have a row of its own, and its discussion may stand unopened in another.</summary>
    [Fact]
    public void A_comment_edited_and_then_deleted_in_one_row_is_so_in_its_own_row_and_counted_out_in_the_others()
    {
        var mine = new MyCommentsResponse(false, false, [Another], [Another], [], [], 0, new Dictionary<Guid, int>()) { Editable = [Another] };
        _comments.On("GetMineAsync", ApiResult<MyCommentsResponse>.Ok(mine));
        _comments.On("DeleteAsync", ApiResult.Ok());
        _comments.On("EditAsync", ApiResult.Ok());
        _comments.OnEach("GetThreadAsync",
            Thread(),
            ApiResult<CommentThreadResponse>.Ok(new("reason", Argument, Bill, 2, true, true, [Said(Comment), Said(Another) with { Text = "Pataisyta." }])),
            ApiResult<CommentThreadResponse>.Ok(new("reason", Argument, Bill, 1, true, true, [Said(Comment)])));
        IRenderedComponent<CommentBubble> Bubble(Guid id) => Render<CommentBubble>(p => p.Add(c => c.CommentId, id).Add(c => c.Text, "O kaip bus?").Add(c => c.Id, $"row-{id:N}-more"));
        var (edited, above) = (Bubble(Another), Bubble(Comment));
        var unopened = OnArgument(0, null);
        var row = OnComment(0, new(false, false, null));
        row.Find("details.discuss").TriggerEvent("ontoggle", new EventArgs());
        row.WaitForAssertion(() => row.FindAll($"#{Place}-comment-{Another:N}-delete").Count.ShouldBe(1));

        row.Find($"#{Place}-comment-{Another:N}-edit").Click();
        row.Find($"#{Place}-comment-{Another:N}-edit-text").Input("Pataisyta.");
        row.Find($"#{Place}-comment-{Another:N}-edit-form").Submit();
        edited.WaitForAssertion(() => edited.Markup.ShouldContain("Pataisyta."));
        edited.Markup.ShouldNotContain("O kaip bus?");

        row.Find($"#{Place}-comment-{Another:N}-delete").Click();
        row.Find($"#{Place}-comment-{Another:N}-delete-yes").Click();
        unopened.WaitForAssertion(() => unopened.Find(".discuss > summary").TextContent.ShouldBe("Komentarai (1)"));
        row.Find(".discuss > summary").TextContent.ShouldBe("Komentarai");
        edited.WaitForAssertion(() => edited.FindAll(".feed__gone").Count.ShouldBe(1, "the stylesheet takes its row away"));
        edited.Markup.ShouldNotContain("Pataisyta.");
        above.Markup.ShouldContain("O kaip bus?");
    }

    private static ApiResult<CommentThreadResponse> Of(int count, params CommentResponse[] items) =>
        ApiResult<CommentThreadResponse>.Ok(new("reason", Argument, Bill, count, true, true, items));

    private IRenderedComponent<CommentBubble> Bubble(Guid id) =>
        Render<CommentBubble>(p => p.Add(c => c.CommentId, id).Add(c => c.Text, "O kaip bus?").Add(c => c.Id, $"row-{id:N}-more"));

    /// <summary>The caller may edit and delete <see cref="Another"/>.</summary>
    private void OwnAnother() => _comments.On("GetMineAsync", ApiResult<MyCommentsResponse>.Ok(
        new MyCommentsResponse(false, false, [Another], [Another], [], [], 0, new Dictionary<Guid, int>()) { Editable = [Another] }));

    private static void OpenDiscussion(IRenderedComponent<TextActions> row)
    {
        row.Find("details.discuss").TriggerEvent("ontoggle", new EventArgs());
        row.WaitForAssertion(() => row.FindAll("li.comment").Count.ShouldBeGreaterThan(0));
    }

    private static void Delete(IRenderedComponent<TextActions> row, string place)
    {
        row.Find($"#{place}-comment-{Another:N}-delete").Click();
        row.Find($"#{place}-comment-{Another:N}-delete-yes").Click();
    }

    private IRenderedComponent<TextActions> RowOf(string place, Guid? comment) => Render<TextActions>(p => p
        .Add(c => c.Place, place).Add(c => c.Number, Bill).Add(c => c.Kind, "reason").Add(c => c.TargetId, Argument).Add(c => c.Count, 2)
        .Add(c => c.MarkOn, comment ?? Argument).Add(c => c.OnComment, comment is not null).Add(c => c.Marks, 0));

    /// <summary>The deletion is known from its own answer; the reading after it may fail, and the next one counts nothing twice.</summary>
    [Fact]
    public void A_deleted_comment_goes_from_every_row_at_once_though_the_discussion_cannot_be_read_again()
    {
        OwnAnother();
        _comments.On("DeleteAsync", ApiResult.Ok());
        _comments.On("GetThreadAsync", Thread());
        var bubble = Bubble(Another);
        var (row, open, unopened) = (RowOf("row-a", null), RowOf("row-b", null), RowOf("row-c", null));
        OpenDiscussion(row);
        OpenDiscussion(open);
        open.Find("[id^=comments-write]").Click();
        open.Find("[id^=comment-text]").Input("Pusė minties");

        _comments.OnTask("GetThreadAsync", ApiFake.Unreachable<CommentThreadResponse>());
        Delete(row, "row-a");
        bubble.WaitForAssertion(() => bubble.FindAll(".feed__gone").Count.ShouldBe(1));
        foreach (var one in new[] { row, open, unopened })
        {
            one.WaitForAssertion(() => one.Find(".discuss > summary").TextContent.ShouldBe("Komentarai (1)"));
            one.FindAll($"[id$='comment-{Another:N}']").ShouldBeEmpty();
        }

        _comments.On("GetThreadAsync", Of(1, Said(Comment)));
        row.InvokeAsync(() => Services.GetRequiredService<CommentState>().Forget(Bill));
        open.WaitForAssertion(() => open.Find(".discuss > summary").TextContent.ShouldBe("Komentarai (1)", "counted out once"));
        open.Find("[id^=comment-text]").GetAttribute("value").ShouldBe("Pusė minties");
    }

    /// <summary>The row of a comment gone meanwhile stays while something is half written under it, without the comment's text.</summary>
    [Theory]
    [InlineData("Pusė minties", true)]
    [InlineData("", false)]
    public void A_half_written_comment_keeps_the_row_of_a_comment_deleted_in_another(string draft, bool stays)
    {
        OwnAnother();
        _comments.On("DeleteAsync", ApiResult.Ok());
        _comments.On("WriteAsync", ApiResult<CommentCreatedResponse>.Ok(new(Guid.CreateVersion7())));
        _comments.OnCall("GetThreadAsync", _ => _comments.Calls.Contains("DeleteAsync") ? Of(1, Said(Comment)) : Thread());
        var host = RowOf("row-b", Another);
        var row = RowOf("row-a", null);
        OpenDiscussion(row);
        OpenDiscussion(host);
        host.Find("[id^=comments-write]").Click();
        host.Find("[id^=comment-text]").Input(draft);

        Delete(row, "row-a");
        host.WaitForAssertion(() => host.FindAll(".feed__held").Count.ShouldBe(stays ? 1 : 0, "the stylesheet keeps the row by it"));
        host.FindAll("#row-b-mark").ShouldBeEmpty("nothing to agree with");
        host.Find(".discuss > summary").TextContent.ShouldBe("Komentarai (1)", "the one that is left");
        if (stays)
        {
            host.Find("[id^=comment-text]").GetAttribute("value").ShouldBe(draft);
            host.Find("[id^=comment-form]").Submit();
            _comments.Calls.CountOf("WriteAsync").ShouldBe(1);
        }
    }

    /// <summary>Two edits from two rows, whose readings are answered in the other order: every copy keeps the second.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_answer_late_after_a_later_edit_changes_no_row_back(bool firstRowsRefreshFails)
    {
        OwnAnother();
        _comments.On("EditAsync", ApiResult.Ok());
        _comments.On("GetThreadAsync", Thread());
        var bubble = Bubble(Another);
        var (first, second, unopened) = (RowOf("row-a", null), RowOf("row-b", null), RowOf("row-c", null));
        OpenDiscussion(first);
        OpenDiscussion(second);
        void Edit(IRenderedComponent<TextActions> row, string place, string text)
        {
            row.Find($"#{place}-comment-{Another:N}-edit").Click();
            row.Find($"#{place}-comment-{Another:N}-edit-text").Input(text);
            row.Find($"#{place}-comment-{Another:N}-edit-form").Submit();
        }

        var late = new TaskCompletionSource<ApiResult<CommentThreadResponse>>();
        _comments.OnTask("GetThreadAsync", late.Task);
        Edit(first, "row-a", "Pirmas taisymas.");
        bubble.WaitForAssertion(() => bubble.Markup.ShouldContain("Pirmas taisymas."));

        var edited = Of(3, Said(Comment), Said(Another) with { Text = "Antras taisymas." }, Said(Guid.CreateVersion7()));
        // The second edit has the first row read again, then its own.
        _comments.OnEachTask("GetThreadAsync", firstRowsRefreshFails ? ApiFake.Unreachable<CommentThreadResponse>() : Task.FromResult(edited), Task.FromResult(edited));
        Edit(second, "row-b", "Antras taisymas.");
        second.WaitForAssertion(() => second.Markup.ShouldContain("Antras taisymas."));
        late.SetResult(Of(2, Said(Comment), Said(Another) with { Text = "Pirmas taisymas." }));

        first.WaitForAssertion(() => first.FindAll("li.comment").Count.ShouldBe(3));
        foreach (var markup in new[] { bubble.Markup, first.Markup, second.Markup })
        {
            markup.ShouldContain("Antras taisymas.");
            markup.ShouldNotContain("Pirmas taisymas.");
        }

        unopened.Find(".discuss > summary").TextContent.ShouldBe("Komentarai (3)");
    }

    /// <summary>A restored older comment takes a place on the first page: the one pushed onto the next page was not deleted.</summary>
    [Fact]
    public void A_comment_pushed_onto_the_next_page_is_not_gone_and_a_restored_one_comes_back()
    {
        static CommentResponse Nth(int n) => Said(Guid.Parse($"0193a1b2-0000-7000-8000-0000000003{n:D2}")) with { CreatedAt = DateTimeOffset.UnixEpoch.AddHours(n) };
        static CommentThreadResponse Page(int count, IEnumerable<int> items) => new("reason", Argument, Bill, count, true, true, items.Select(Nth).ToList());
        var ten = Page(10, Enumerable.Range(2, 10));
        CommentsReread.Missing(ten, Page(11, Enumerable.Range(1, 10))).ShouldBeEmpty("the eleventh stands on the next page");
        CommentsReread.Missing(ten, Page(10, [1, 2, 4, 5, 6, 7, 8, 9, 10, 11])).ToArray().ShouldBe([Nth(3).Id]);
        CommentsReread.Missing(ten, Page(9, Enumerable.Range(2, 9))).ToArray().ShouldBe([Nth(11).Id], "all were read: the last one is gone");

        var (pushed, hidden) = (Bubble(Nth(11).Id), Bubble(Nth(3).Id));
        var state = Services.GetRequiredService<CommentState>();
        state.Tell(state.Ask(), ten, Page(20, [1, 2, 4, 5, 6, 7, 8, 9, 10]));
        pushed.FindAll(".feed__gone").ShouldBeEmpty();
        hidden.WaitForAssertion(() => hidden.FindAll(".feed__gone").Count.ShouldBe(1));
        state.Tell(state.Ask(), null, Page(11, Enumerable.Range(1, 11)));
        hidden.WaitForAssertion(() => hidden.FindAll(".feed__gone").ShouldBeEmpty("restored meanwhile"));
    }

    /// <summary>
    /// One discussion in two rows, 30 of 30 loaded in the first and 10 in the second, and an early comment restored: read again by the second
    /// alone, it stands in both at once and nothing is left where no "Rodyti daugiau komentarų" reaches.
    /// </summary>
    [Fact]
    public void A_comment_restored_among_the_first_stands_in_every_row_and_every_comment_is_reached_once()
    {
        static CommentResponse Nth(int n) => Said(Guid.Parse($"0193a1b2-0000-7000-8000-0000000004{n:D2}")) with { CreatedAt = DateTimeOffset.UnixEpoch.AddHours(n) };
        static string[] Ids(IRenderedComponent<TextActions> row, string place) => row.FindAll("li.comment").Select(c => c.Id![$"{place}-comment-".Length..]).ToArray();
        var now = Enumerable.Range(1, 31).Where(n => n != 4).ToList();
        _comments.On("GetMineAsync", MyComments(false));
        _comments.OnCall("GetThreadAsync", a =>
        {
            var from = a.Length > 3 && a[3] is string cursor ? int.Parse(cursor, System.Globalization.CultureInfo.InvariantCulture) : 0;
            return ApiResult<CommentThreadResponse>.Ok(new("reason", Argument, Bill, now.Count, true, true, now.Skip(from).Take(Math.Max((int?)a[2] ?? 10, 10)).Select(Nth).ToList()));
        });
        var (whole, part) = (RowOf("row-a", null), RowOf("row-b", null));
        foreach (var row in new[] { whole, part })
        {
            row.Find("details.discuss").TriggerEvent("ontoggle", new EventArgs());
            row.WaitForAssertion(() => row.FindAll("li.comment").Count.ShouldBe(10));
        }

        whole.Find(".show-more__link").Click();
        whole.WaitForAssertion(() => whole.FindAll("li.comment").Count.ShouldBe(30));
        part.FindAll("li.comment").Count.ShouldBe(10);

        // A moderator restored the fourth; the second row's own reading is the first to know.
        now.Insert(3, 4);
        var state = Services.GetRequiredService<CommentState>();
        var ten = new CommentThreadResponse("reason", Argument, Bill, 31, true, true, now.Take(10).Select(Nth).ToList());
        part.InvokeAsync(() => state.Tell(state.Ask(), null, ten));

        var all = now.Select(n => Nth(n).Id.ToString("N")).ToArray();
        whole.WaitForAssertion(() => Ids(whole, "row-a").ShouldBe(all));
        whole.FindAll(".show-more__link").ShouldBeEmpty();
        Ids(part, "row-b").ShouldBe(all[..10]);
        part.Find(".show-more__link").Click();
        part.WaitForAssertion(() => Ids(part, "row-b").ShouldBe(all[..30]));
        part.Find(".show-more__link").Click();
        part.WaitForAssertion(() => Ids(part, "row-b").ShouldBe(all));
        part.FindAll(".show-more__link").ShouldBeEmpty();
    }

    /// <summary>One hidden early on by someone else goes from a row that shows more than was read; what comes later stays.</summary>
    [Fact]
    public void A_comment_gone_from_the_part_that_was_read_goes_from_a_longer_row()
    {
        static CommentResponse Nth(int n) => Said(Guid.Parse($"0193a1b2-0000-7000-8000-0000000005{n:D2}")) with { CreatedAt = DateTimeOffset.UnixEpoch.AddHours(n) };
        static CommentThreadResponse Of(int count, IEnumerable<int> items) => new("reason", Argument, Bill, count, true, true, items.Select(Nth).ToList());
        var longer = Of(14, Enumerable.Range(1, 14));
        var read = new CommentsReread(Of(13, [1, 3, 4, 5]), new HashSet<Guid>(), FromStart: true).Over(longer);
        read.Items.Select(c => c.Id).ShouldBe(Enumerable.Range(1, 14).Where(n => n != 2).Select(n => Nth(n).Id));
        // Known without reading: what the other row does not show says nothing.
        new CommentsReread(Of(14, [1, 3, 4, 5]), new HashSet<Guid>()).Over(longer).Items.Count.ShouldBe(14);
    }

    [Fact]
    public void Under_a_comments_row_the_discussion_holds_the_others_and_follows_what_is_done_elsewhere()
    {
        _comments.On("GetMineAsync", MyComments(false));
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
        _comments.On("GetMineAsync", MyComments(false));
        _comments.On("GetThreadAsync", ApiResult<CommentThreadResponse>.Ok(new CommentThreadResponse("reason", Argument, Bill, 0, true, true, [])));
        var row = OnArgument(0, new(false, false, null));
        row.Find("details.discuss").TriggerEvent("ontoggle", new EventArgs());
        row.WaitForAssertion(() => row.FindAll("textarea").Count.ShouldBe(1));
        row.FindAll("[id^=comments-none]").ShouldBeEmpty();

        // The person's own presses move the cursor: to "Komentuoti" when the box closes, into the box when it opens, to what was written.
        row.Find("form button[type=button].btn--plain").Click();
        row.WaitForAssertion(() => JSInterop.VerifyFocusAsyncInvoke());
        row.Find("[id^=comments-write]").Click();
        row.WaitForAssertion(() => JSInterop.VerifyFocusAsyncInvoke(2));
    }

    [Fact]
    public void Who_may_not_write_reads_that_there_are_no_comments()
    {
        _comments.On("GetMineAsync", ApiResult<MyCommentsResponse>.Ok(new MyCommentsResponse(false, true, [], [], [], [], 0, new Dictionary<Guid, int>())));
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
