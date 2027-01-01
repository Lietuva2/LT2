using System.Reflection;
using Bunit;
using FluentValidation;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Lt2.Web.Client.Parliament;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.29.4: the form "Kalbų santraukos" keeps who answered while other things are edited, also when two speakers have the
/// same name, and asks which of them is meant when only the name is typed.
/// </summary>
public sealed class DebateDialogTests : BunitContext
{
    private const string ByNumber = "mp:101";
    private const string ByName = "name:Jonas Petraitis";

    public DebateDialogTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        var proxy = DispatchProxy.Create<IDebateModerationApi, ApiFake>();
        Services.AddSingleton(proxy);
        Api = (ApiFake)(object)proxy;
        Services.AddSingleton<IValidator<DebateSaveRequest>, DebateSaveRequestValidator>();
        Services.AddSingleton(DispatchProxy.Create<IVoteModerationApi, ApiFake>());
        Api.On("SaveDebateAsync", ApiResult.Ok());
        AddAuthorization().SetAuthorized("moderatorius@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    private ApiFake Api { get; }

    private IStringLocalizer<AppealUi> L => Services.GetRequiredService<IStringLocalizer<AppealUi>>();

    private static DebateSpeakerResponse Speaker(string key, string name, string? faction = null, string? role = null, DebateReplyResponse? reply = null) =>
        new(key, null, name, role, faction, "other", "none", null, null, reply is null ? null : "Klausė, kada įsigalios.", 1, reply);

    private IRenderedComponent<VoteModeration> Open(DebateReplyResponse? reply, params DebateSpeakerResponse[] others)
    {
        var debate = new DebateResponse(null, null, null, "moderator", DateTimeOffset.UnixEpoch, [Speaker("mp:7", "Ona Jonaitienė", "Pilietinė sąjunga", reply: reply), .. others]);
        Api.On("GetDebateAsync", ApiResult<DebateModerationResponse>.Ok(new DebateModerationResponse(5, "https://seimas.test/posedis", debate)));
        var panel = Render<VoteModeration>(p => p.Add(x => x.VoteId, 5).Add(x => x.HasDebate, true));
        panel.Find("#debate-edit").Click();
        return panel;
    }

    private DebateSpeakerSave Saved() => ((DebateSaveRequest)Api.Arguments[Api.Calls.ToList().LastIndexOf("SaveDebateAsync")][1]!).Speakers[0];

    [Theory]
    [InlineData(ByNumber, "Jonas Petraitis (Reformų partija)")]
    [InlineData(ByName, "Jonas Petraitis (kalbėtojas Nr. 3)")]
    public void An_edit_elsewhere_keeps_which_of_two_namesakes_answered(string key, string shown)
    {
        var panel = Open(new DebateReplyResponse(key, null, "Jonas Petraitis", null, null, "Atsakė, kad sausį."),
            Speaker(ByNumber, "Jonas Petraitis", "Reformų partija"), Speaker(ByName, "Jonas Petraitis"));

        panel.Find("#debate-replied-by-0").GetAttribute("value").ShouldBe(shown);
        panel.FindAll("#debate-names option").Select(o => o.GetAttribute("value")).ShouldBe(
            ["Ona Jonaitienė", "Jonas Petraitis (Reformų partija)", "Jonas Petraitis (kalbėtojas Nr. 3)"]);
        panel.Find("#debate-text-0").Input("Klausė, kada įstatymas įsigalios.");
        panel.Find("#debate-form").Submit();

        panel.WaitForAssertion(() => Saved().RepliedBy.ShouldBe(key));
        Saved().Text.ShouldBe("Klausė, kada įstatymas įsigalios.");
    }

    [Fact]
    public void A_name_several_have_is_asked_about_and_the_one_picked_is_saved()
    {
        var panel = Open(new DebateReplyResponse(ByNumber, null, "Jonas Petraitis", null, null, "Atsakė, kad sausį."),
            Speaker(ByNumber, "Jonas Petraitis", "Reformų partija"), Speaker(ByName, "Jonas Petraitis"));

        panel.Find("#debate-replied-by-0").Input("Jonas Petraitis");
        panel.Find("#debate-form").Submit();

        panel.Find("#debate-replied-by-0-error").TextContent.ShouldContain(L.Format("DebateMod.RepliedBy.Several", "Jonas Petraitis"));
        Api.Calls.CountOf("SaveDebateAsync").ShouldBe(0);

        panel.Find("#debate-replied-by-0").Input("Jonas Petraitis (kalbėtojas Nr. 3)");
        panel.Find("#debate-form").Submit();
        panel.WaitForAssertion(() => Saved().RepliedBy.ShouldBe(ByName));
    }

    [Fact]
    public void Someone_not_listed_stays_so_while_the_field_is_untouched_and_a_typed_name_only_one_has_is_theirs()
    {
        var panel = Open(new DebateReplyResponse(ByName, null, "Jonas Petraitis", null, null, "Atsakė, kad sausį."), Speaker(ByNumber, "Jonas Petraitis", "Reformų partija"));

        panel.Find("#debate-replied-by-0").GetAttribute("value").ShouldBe("Jonas Petraitis");
        panel.Find("#debate-form").Submit();
        panel.WaitForAssertion(() => Saved().RepliedBy.ShouldBe(ByName));

        panel.Find("#debate-edit").Click();
        panel.Find("#debate-replied-by-0").Input("jonas petraitis ");
        panel.Find("#debate-form").Submit();
        panel.WaitForAssertion(() => Saved().RepliedBy.ShouldBe(ByNumber));
    }

    private IRenderedComponent<VoteModeration> Listed(params DebateSpeakerResponse[] speakers)
    {
        Api.On("GetDebateAsync", ApiResult<DebateModerationResponse>.Ok(
            new DebateModerationResponse(5, "https://seimas.test/posedis", new DebateResponse(null, null, null, "moderator", DateTimeOffset.UnixEpoch, speakers))));
        return Render<VoteModeration>(p => p.Add(x => x.VoteId, 5).Add(x => x.HasDebate, true));
    }

    private List<DebateSpeakerSave> AllSaved() => [.. ((DebateSaveRequest)Api.Arguments[Api.Calls.ToList().LastIndexOf("SaveDebateAsync")][1]!).Speakers];

    /// <summary>The list may be read from the Seimas again between closing the form and opening it.</summary>
    [Fact]
    public void Text_typed_about_a_speaker_no_longer_listed_waits_to_be_copied_or_discarded()
    {
        var ona = Speaker("mp:7", "Ona Jonaitienė", "Pilietinė sąjunga");
        var jonas = Speaker(ByNumber, "Jonas Petraitis", "Reformų partija");
        var panel = Listed(ona, jonas);
        panel.Find("#debate-edit").Click();
        panel.Find("#debate-text-0").Input("Pristatė projektą.");
        panel.Find("#debate-text-1").Input("Klausė, kada įsigalios.");
        panel.Find("#debate-close").Click();

        for (var opened = 0; opened < 2; opened++)
        {
            panel = Listed(ona);
            panel.Find("#draft-continue-summaries-vote").Click();
            panel.Find("#debate-text-0").GetAttribute("value").ShouldBe("Pristatė projektą.");
            var left = panel.Find("#debate-unlisted").TextContent;
            left.ShouldContain("Jonas Petraitis");
            left.ShouldContain("Klausė, kada įsigalios.");
            panel.Find("#debate-form").Submit();
            panel.Markup.ShouldContain(L["DebateMod.Unlisted.First"]);
            Api.Calls.CountOf("SaveDebateAsync").ShouldBe(0, "saving would lose it");
            panel.Find("#debate-close").Click();
        }

        // Listed again: the text is back beside its speaker.
        panel = Listed(jonas, ona);
        panel.Find("#draft-continue-summaries-vote").Click();
        panel.FindAll("#debate-unlisted").ShouldBeEmpty();
        panel.Find("#debate-text-0").GetAttribute("value").ShouldBe("Klausė, kada įsigalios.");
        panel.Find("#debate-close").Click();

        panel = Listed(ona);
        panel.Find("#draft-continue-summaries-vote").Click();
        panel.Find("#debate-unlisted button").Click();
        panel.FindAll("#debate-unlisted").ShouldBeEmpty();
        panel.Find("#debate-form").Submit();
        panel.WaitForAssertion(() => AllSaved().ShouldHaveSingleItem().Text.ShouldBe("Pristatė projektą."));
    }

    [Fact]
    public void A_kept_answer_stays_with_its_namesake_when_the_list_is_in_another_order()
    {
        const string Faction = "Reformų partija";
        var (ona, one, other) = (Speaker("mp:7", "Ona Jonaitienė"), Speaker("mp:101", "Jonas Petraitis", Faction), Speaker("mp:102", "Jonas Petraitis", Faction));
        var panel = Listed(ona, one, other);
        panel.Find("#debate-edit").Click();
        panel.Find("#debate-replied-by-0").Input($"Jonas Petraitis ({Faction}, kalbėtojas Nr. 2)");
        panel.Find("#debate-text-0").Input("Klausė, kada įsigalios.");
        panel.Find("#debate-reply-0").Input("Atsakė, kad sausį.");
        panel.Find("#debate-close").Click();

        panel = Listed(ona, other, one);
        panel.Find("#draft-continue-summaries-vote").Click();
        panel.Find("#debate-replied-by-0").GetAttribute("value").ShouldBe($"Jonas Petraitis ({Faction}, kalbėtojas Nr. 3)");
        panel.Find("#debate-form").Submit();
        panel.WaitForAssertion(() => AllSaved()[0].RepliedBy.ShouldBe("mp:101"));
    }

    [Theory]
    [InlineData(true)] // only the other namesake is left, so the bare name would now be theirs
    [InlineData(false)] // nobody of the name is left
    public void A_kept_answer_of_a_speaker_no_longer_listed_is_asked_about_again(bool otherLeft)
    {
        var (ona, one, other) = (Speaker("mp:7", "Ona Jonaitienė"), Speaker("mp:101", "Jonas Petraitis"), Speaker("mp:102", "Jonas Petraitis"));
        var panel = Listed(ona, one);
        panel.Find("#debate-edit").Click();
        panel.Find("#debate-replied-by-0").Input("Jonas Petraitis");
        panel.Find("#debate-text-0").Input("Klausė, kada įsigalios.");
        panel.Find("#debate-reply-0").Input("Atsakė, kad sausį.");
        panel.Find("#debate-close").Click();

        for (var opened = 0; opened < 2; opened++)
        {
            panel = otherLeft ? Listed(ona, other) : Listed(ona);
            panel.Find("#draft-continue-summaries-vote").Click();
            var asked = L.Format("DebateMod.RepliedBy.Changed", "Jonas Petraitis");
            panel.Find("#debate-replied-by-0-error").TextContent.ShouldContain(asked);
            panel.Find("#debate-reply-0").GetAttribute("value").ShouldBe("Atsakė, kad sausį.");
            panel.Find("#debate-form").Submit();
            panel.Find("#debate-replied-by-0-error").TextContent.ShouldContain(asked);
            Api.Calls.CountOf("SaveDebateAsync").ShouldBe(0);
            panel.Find("#debate-close").Click();
        }

        panel.Find("#draft-continue-summaries-vote").Click();
        panel.Find("#debate-replied-by-0").Input("");
        panel.Find("#debate-replied-by-0").Input("Jonas Petraitis");
        panel.Find("#debate-form").Submit();
        panel.WaitForAssertion(() => AllSaved()[0].RepliedBy.ShouldBe(otherLeft ? "mp:102" : ByName));
    }

    [Fact]
    public void Namesakes_with_the_same_words_beside_them_are_told_apart_by_their_number()
    {
        var names = DebateSpeakerNames.Of([("a", "Jonas Petraitis", "Reformų partija"), ("b", "Jonas Petraitis", "Reformų partija"), ("c", "Rūta Mockutė", null)], n => "Nr. " + n);
        names.Select(n => n.Label).ShouldBe(["Jonas Petraitis (Reformų partija, Nr. 1)", "Jonas Petraitis (Reformų partija, Nr. 2)", "Rūta Mockutė"]);
        DebateSpeakerNames.KeyOf(names, "Rasa Nesantė").ShouldBe("name:Rasa Nesantė");
    }
}
