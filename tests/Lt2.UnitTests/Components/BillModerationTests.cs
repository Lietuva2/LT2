using System.Reflection;
using Bunit;
using Bunit.TestDoubles;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.12.3 (owner, 2026-12-29): the moderators have no section on a bill's page. The actions on the description stand beside
/// it, every other one in "Moderuoti" in the header line, and each opens its form in a dialog that loses no typed text.
/// </summary>
public sealed class BillModerationTests : BunitContext
{
    private const string Bill = "XVP-0412";
    private static readonly Guid Item = Guid.Parse("0193a1b2-0000-7000-8000-000000000412");
    private static readonly QueueReportResponse Report = new(Guid.Parse("0193a1b2-0000-7000-8000-000000000001"), "inaccurate", "Neminima, nuo kada taikoma.", DateTimeOffset.UnixEpoch);

    private readonly ApiFake _moderation;
    private readonly ApiFake _comments;

    public BillModerationTests()
    {
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        Services.AddSingleton(DispatchProxy.Create<IAppealsApi, ApiFake>());
        var moderation = DispatchProxy.Create<IModerationApi, ApiFake>();
        _moderation = (ApiFake)(object)moderation;
        _moderation.On("GetAiAsync", ApiResult<AiStatusResponse>.Ok(new AiStatusResponse(false)));
        Services.AddSingleton(moderation);
        var comments = DispatchProxy.Create<ICommentModerationApi, ApiFake>();
        _comments = (ApiFake)(object)comments;
        Services.AddSingleton(comments);
        Services.AddSingleton(DispatchProxy.Create<Lt2.Api.Contracts.Auth.IAuthApi, ApiFake>());
        MeFakes.Add(Services);
        AddAuthorization().SetAuthorized("moderatorius@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        Reported();
        Answers();
    }

    private string Text(string key) => Services.GetRequiredService<IStringLocalizer<AppealUi>>()[key];

    /// <summary>The bill's comments, each with a number of open reports.</summary>
    private void Reported(params (Guid Id, string Text)[] comments) =>
        _comments.On("GetOnBillAsync", ApiResult<IReadOnlyList<QueueCommentResponse>>.Ok([.. comments.Select(c => new QueueCommentResponse(
            c.Id, new BillRefResponse(Bill, "Gyventojų pajamų mokesčio įstatymo pataisa"), new CommentAuthorResponse("person", null, null, null, null), c.Text, DateTimeOffset.UnixEpoch, "published", [Report],
            new CommentContextResponse("reason", Guid.NewGuid(), "Argumentas", null, null, null, true), null, null, null))]));

    private void Answers(string status = "open", bool openItems = false, bool onDescription = false, bool held = false, string? source = "moderator", string description = "Projektas keičia tarifą.", bool noRecord = false) =>
        _moderation.On("GetBillAsync", ApiResult<ModerationBillResponse>.Ok(new ModerationBillResponse(
            noRecord ? null : Item, Bill, status, description, source, 100, "default", held, null, openItems || onDescription, [], null, onDescription ? [Report] : [])));

    private IRenderedComponent<BillModeration> OnBill() => Render<BillModeration>(p => p.Add(c => c.Number, Bill));

    private IRenderedComponent<DescriptionModeration> OnDescription() => Render<DescriptionModeration>(p => p.Add(c => c.Number, Bill).Add(c => c.ESeimasUrl, "https://e-seimas.lrs.lt/bandymas"));

    private static string[] Offered<T>(IRenderedComponent<T> part) where T : IComponent => [.. part.FindAll("[data-action]").Select(b => b.GetAttribute("data-action")!)];

    [Fact]
    public void The_descriptions_actions_stand_beside_it_and_every_other_one_in_the_headers_Moderuoti()
    {
        var beside = OnDescription();
        var header = OnBill();

        Offered(beside).ShouldBe(["describe", "check", "interest", "undescribe"]);
        beside.Find(".actions > [data-action]").GetAttribute("data-action").ShouldBe("describe", "writing or correcting is one press away");
        Offered(header).ShouldBe(["planned", "threshold", "close", "hold", "urgent", "hide"]);
        header.Find(".menu__trigger").GetAttribute("aria-label").ShouldBe("Moderuoti", "an icon alone (owner, 2026-12-30)");
        header.Find(".menu__trigger").GetAttribute("title").ShouldBe("Moderuoti");
        header.Find(".menu__trigger").TextContent.ShouldBeEmpty("nothing waits");
        header.FindAll(".actions > [data-action]").ShouldBeEmpty();
    }

    /// <summary>"Palikti" stands once: beside the description while something is reported about it, else in the header's menu, counted on its button.</summary>
    [Fact]
    public void Palikti_stands_where_the_reports_are_and_only_there()
    {
        Answers(onDescription: true, source: "ai");
        var beside = OnDescription();
        beside.Find("#moderate-description-reports").TextContent.ShouldContain("Neminima, nuo kada taikoma.");
        beside.FindAll(".actions > [data-action]").Select(b => b.GetAttribute("data-action")).ShouldBe(["keep", "describe"]);
        Offered(OnBill()).ShouldNotContain("keep");
    }

    [Fact]
    public void What_waits_on_the_bill_itself_is_counted_on_Moderuoti()
    {
        var comment = Guid.Parse("0193a1b2-0000-7000-8000-0000000000c1");
        Answers(openItems: true);
        Reported((comment, "Ne į temą."));
        var header = OnBill();

        header.Find(".menu__trigger").GetAttribute("aria-label").ShouldBe("Moderuoti (2)", "\"Palikti\" and one reported comment");
        header.Find(".menu__trigger").TextContent.ShouldBe("2", "beside the icon");
        Offered(header)[0].ShouldBe("keep");
        Offered(OnDescription()).ShouldNotContain("keep");
        header.Find($"a.menu__item#moderate-comment-{comment}").GetAttribute("href").ShouldBe(Lt2.Vocabulary.BillTextLinks.ToComment(Bill, comment));
    }

    [Fact]
    public void A_held_bill_shows_the_way_to_release_it_beside_Moderuoti()
    {
        Answers(held: true);
        OnBill().Find(".actions > [data-action]").GetAttribute("data-action").ShouldBe("release");
    }

    [Fact]
    public void A_finished_bill_without_a_record_offers_only_writing_its_description()
    {
        Answers("closed", description: "", source: null, noRecord: true);
        var beside = OnDescription();
        beside.Find("button[data-action=describe]").TextContent.ShouldBe(Text("Mod.Action.write"));
        beside.FindAll(".menu__trigger").ShouldBeEmpty("nothing else applies");
    }

    [Fact]
    public void A_form_closed_with_something_typed_keeps_it_until_it_is_sent_or_discarded()
    {
        _moderation.On("WriteDescriptionAsync", ApiResult.Ok());
        var key = "description-" + Item;
        var beside = OnDescription();
        beside.Find("button[data-action=describe]").Click();
        beside.Find($"#action-official-{key} a").GetAttribute("href").ShouldBe("https://e-seimas.lrs.lt/bandymas");

        // Closed as it was opened: nothing to keep.
        beside.Find($"#action-dialog-{key}").TriggerEvent("oncancel", EventArgs.Empty);
        beside.FindAll("dialog").ShouldBeEmpty();
        beside.FindAll("[id^='draft-']").ShouldBeEmpty();

        beside.Find("button[data-action=describe]").Click();
        beside.Find($"#describe-{key}").Input("Projektas keičia pajamų mokesčio tarifą.");
        beside.Find($"#action-dialog-{key}").TriggerEvent("oncancel", EventArgs.Empty);
        beside.Find($"#draft-describe-{key}").TextContent.ShouldContain(Text("Mod.Action.describe"));

        // The page opened again in the same tab still has it, also from the action's own button.
        var again = OnDescription();
        again.Find("button[data-action=describe]").Click();
        again.Find($"#describe-{key}").GetAttribute("value").ShouldBe("Projektas keičia pajamų mokesčio tarifą.");
        again.Find($"#statement-{key}").Input("Patikslinta.");
        again.Find($"#action-form-{key}").Submit();
        again.FindAll("dialog").ShouldBeEmpty();
        again.FindAll("[id^='draft-']").ShouldBeEmpty();
        again.Markup.ShouldContain(Text("Mod.Done.describe"));
    }

    [Fact]
    public void A_page_left_with_the_form_open_keeps_what_was_typed_and_Atmesti_forgets_it()
    {
        var key = "description-" + Item;
        var beside = OnDescription();
        beside.Find("button[data-action=describe]").Click();
        beside.Find($"#statement-{key}").Input("Pradėta.");
        beside.FindComponent<ModerationActions>().Instance.Dispose();

        var again = OnDescription();
        again.Find($"#draft-discard-describe-{key}").Click();
        again.FindAll("[id^='draft-']").ShouldBeEmpty();
        again.Find("button[data-action=describe]").Click();
        again.Find($"#statement-{key}").GetAttribute("value").ShouldBeNullOrEmpty();
    }

    /// <summary>The browser asks before the tab is closed or reloaded (design 8.12.3) for as long as a typed text waits, not for as long as the bill's page is open.</summary>
    [Fact]
    public void The_browser_is_told_of_a_typed_text_until_it_is_sent_or_discarded_also_after_the_page_is_left()
    {
        List<bool> Told() => [.. JSInterop.Invocations["lt2Unsaved.keep"].Select(i => (bool)i.Arguments[0]!)];
        var key = "description-" + Item;
        var beside = OnDescription();
        beside.Find("button[data-action=describe]").Click();
        Told().ShouldBeEmpty("nothing typed, nothing to lose");
        beside.Find($"#statement-{key}").Input("Pradėta.");
        beside.WaitForAssertion(() => Told().ShouldBe([true], "typed and not closed yet"));
        beside.FindComponent<ModerationActions>().Instance.Dispose();
        Told().ShouldBe([true], "the page is left: the text waits in the tab");

        var again = OnDescription();
        again.Find($"#draft-discard-describe-{key}").Click();
        again.WaitForAssertion(() => Told().ShouldBe([true, false]));

        again.Find("button[data-action=describe]").Click();
        again.Find($"#statement-{key}").Input("Kita.");
        again.WaitForAssertion(() => Told().ShouldBe([true, false, true]));
        again.Find($"#statement-{key}").Input("");
        again.WaitForAssertion(() => Told().ShouldBe([true, false, true, false], "emptied again"));
    }

    [Fact]
    public void A_refusal_is_said_in_the_dialog_which_stays_open()
    {
        _moderation.On("HoldAsync", ApiResult.Fail(new ApiProblem { Status = 409, Detail = "Projektas jau sulaikytas." }));
        var header = OnBill();
        header.Find("button[data-action=hold]").Click();
        header.Find($"#statement-bill-{Item}").Input("Bandymas.");
        header.Find($"#action-form-bill-{Item}").Submit();
        header.Find("dialog [role=alert]").TextContent.ShouldBe("Projektas jau sulaikytas.");
        header.FindAll(".toast").ShouldBeEmpty("the page behind the dialog cannot be read");
    }
}
