using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Vocabulary;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Lt2.Web.Client.Parliament;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 7.2 and 8.29.4 (owner, 2026-12-30): on a vote's page the moderators have no section, only "Moderuoti", an icon as on a bill's
/// page; its actions open their forms in a dialog that loses no typed text.
/// </summary>
public sealed class VoteModerationTests : BunitContext
{
    private const long Vote = 5;
    private readonly ApiFake _votes;
    private readonly ApiFake _debates;

    public VoteModerationTests()
    {
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        var votes = DispatchProxy.Create<IVoteModerationApi, ApiFake>();
        _votes = (ApiFake)(object)votes;
        Services.AddSingleton(votes);
        var debates = DispatchProxy.Create<IDebateModerationApi, ApiFake>();
        _debates = (ApiFake)(object)debates;
        Services.AddSingleton(debates);
        AddAuthorization().SetAuthorized("moderatorius@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        Classified();
        Said("ai");
    }

    private string Text(string key) => Services.GetRequiredService<IStringLocalizer<AppealUi>>()[key];

    private void Classified(bool corrected = false, bool closes = false) =>
        _votes.On("GetClassificationAsync", ApiResult<VoteClassificationResponse>.Ok(corrected
            ? new VoteClassificationResponse(Vote, VoteKinds.StageResult, BillStages.Adoption, VoteKinds.Amendment, BillStages.Consideration, true, DateTimeOffset.UnixEpoch, "Tai priėmimo balsavimas.", closes)
            : new VoteClassificationResponse(Vote, VoteKinds.Amendment, BillStages.Consideration, VoteKinds.Amendment, BillStages.Consideration, false, null, null, closes)));

    private void Said(string? source) =>
        _debates.On("GetDebateAsync", ApiResult<DebateModerationResponse>.Ok(new DebateModerationResponse(Vote, "https://seimas.test/posedis",
            new DebateResponse(null, null, null, source, source is null ? null : DateTimeOffset.UnixEpoch,
                [new DebateSpeakerResponse("mp:7", null, "Ona Jonaitienė", null, "Pilietinė sąjunga", "other", "none", null, null, null, 1, null)]))));

    private IRenderedComponent<VoteModeration> OnVote(bool debate = true) => Render<VoteModeration>(p => p.Add(c => c.VoteId, Vote).Add(c => c.HasDebate, debate));

    private static string[] Offered(IRenderedComponent<VoteModeration> part) => [.. part.FindAll("[data-action]").Select(b => b.GetAttribute("data-action")!)];

    [Fact]
    public void Everything_a_moderator_does_on_a_vote_is_in_one_icons_menu()
    {
        var part = OnVote();
        part.Find("#vote-mod-more").GetAttribute("aria-label").ShouldBe("Moderuoti");
        part.Find("#vote-mod-more").TextContent.ShouldBeEmpty("an icon alone; nothing waits on a vote");
        part.FindAll(".actions > [data-action]").ShouldBeEmpty();
        Offered(part).ShouldBe(["reclassify", "summaries", "remove-summaries"]);
        part.FindAll("dialog").ShouldBeEmpty();
        part.FindAll(".sheet").ShouldBeEmpty("no section on the page");

        Classified(corrected: true);
        Said(null);
        Offered(OnVote()).ShouldBe(["reclassify", "reset", "summaries"], "nothing to remove before the summaries are written");
        Offered(OnVote(debate: false)).ShouldBe(["reclassify", "reset"], "the debate stands on another vote, or nobody spoke");
    }

    [Fact]
    public void The_closing_vote_of_a_record_says_in_the_menu_why_it_is_not_corrected()
    {
        Classified(closes: true);
        var part = OnVote();
        Offered(part).ShouldBe(["summaries", "remove-summaries"]);
        part.Find(".menu #vote-classification-closing").TextContent.ShouldBe(Text("VoteMod.Closing"));
        OnVote(debate: false).Find(".menu #vote-classification-closing");
    }

    [Fact]
    public void The_dialog_shows_who_classified_the_vote_and_why_and_sends_the_correction()
    {
        Classified(corrected: true);
        _votes.On("CorrectClassificationAsync", ApiResult.Ok());
        var part = OnVote(debate: false);
        part.Find("[data-action=reclassify]").Click();
        part.Find("dialog #vote-classification-now").TextContent.ShouldBe("Klasifikacija: Stadijos balsavimas · Priėmimas.");
        part.Find("#vote-classification-source").TextContent.ShouldContain("Tai priėmimo balsavimas.");
        part.Find("#vote-classification-rules").TextContent.ShouldBe("Taisyklių klasifikacija: Balsuota dėl pasiūlymo · Svarstymas.");

        part.Find("#vote-action-form").Submit();
        part.Find("dialog #vote-statement-error");
        _votes.Calls.CountOf("CorrectClassificationAsync").ShouldBe(0, "a statement is required");

        part.Find("#vote-kind-procedural").Change("procedural");
        part.FindAll("#vote-stage").ShouldBeEmpty("only a stage result has a stage");
        part.Find("#vote-statement").Input("Procedūrinis.");
        part.Find("#vote-action-form").Submit();
        part.WaitForAssertion(() => part.FindAll("dialog").ShouldBeEmpty());
        var sent = (VoteClassificationRequest)_votes.Arguments[_votes.Calls.ToList().IndexOf("CorrectClassificationAsync")][1]!;
        (sent.Kind, sent.Stage, sent.Statement).ShouldBe((VoteKinds.Procedural, null, "Procedūrinis."));
        part.Markup.ShouldContain(Text("VoteMod.Done.reclassify"));
        part.FindAll("[id^='draft-']").ShouldBeEmpty();
    }

    [Fact]
    public void A_form_closed_with_something_typed_keeps_it_until_it_is_sent_or_discarded()
    {
        var part = OnVote();

        // Closed as it was opened: nothing to keep.
        part.Find("[data-action=summaries]").Click();
        part.Find("#debate-sitting-page").GetAttribute("href").ShouldBe("https://seimas.test/posedis");
        part.Find("#debate-dialog").TriggerEvent("oncancel", EventArgs.Empty);
        part.FindAll("dialog").ShouldBeEmpty();
        part.FindAll("[id^='draft-']").ShouldBeEmpty();

        part.Find("[data-action=summaries]").Click();
        part.Find("#debate-text-0").Input("Klausė, kada įsigalios.");
        part.Find("#debate-close").Click();
        part.Find("#draft-summaries-vote").TextContent.ShouldContain(Text("DebateMod.Correct"));

        part.Find("#draft-continue-summaries-vote").Click();
        part.Find("#debate-text-0").GetAttribute("value").ShouldBe("Klausė, kada įsigalios.");
        part.FindAll("#draft-summaries-vote").ShouldBeEmpty("it is open");
        part.Find("#debate-dialog").TriggerEvent("oncancel", EventArgs.Empty);

        // The other form is not touched by it, and a new page of the vote still has the text.
        part.Find("[data-action=reclassify]").Click();
        part.Find("#vote-statement").GetAttribute("value").ShouldBeNullOrEmpty();
        part.Find("#vote-action-close").Click();
        var again = OnVote();
        again.Find("#draft-discard-summaries-vote").Click();
        again.FindAll("[id^='draft-']").ShouldBeEmpty();
        again.Find("[data-action=summaries]").Click();
        again.Find("#debate-text-0").GetAttribute("value").ShouldBeNullOrEmpty();
    }
}
