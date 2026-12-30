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
        var panel = Open(new DebateReplyResponse(key, null, "Jonas Petraitis", null, "Atsakė, kad sausį."),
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
        var panel = Open(new DebateReplyResponse(ByNumber, null, "Jonas Petraitis", null, "Atsakė, kad sausį."),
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
        var panel = Open(new DebateReplyResponse(ByName, null, "Jonas Petraitis", null, "Atsakė, kad sausį."), Speaker(ByNumber, "Jonas Petraitis", "Reformų partija"));

        panel.Find("#debate-replied-by-0").GetAttribute("value").ShouldBe("Jonas Petraitis");
        panel.Find("#debate-form").Submit();
        panel.WaitForAssertion(() => Saved().RepliedBy.ShouldBe(ByName));

        panel.Find("#debate-edit").Click();
        panel.Find("#debate-replied-by-0").Input("jonas petraitis ");
        panel.Find("#debate-form").Submit();
        panel.WaitForAssertion(() => Saved().RepliedBy.ShouldBe(ByNumber));
    }

    [Fact]
    public void Namesakes_with_the_same_words_beside_them_are_told_apart_by_their_number()
    {
        var names = DebateSpeakerNames.Of([("a", "Jonas Petraitis", "Reformų partija"), ("b", "Jonas Petraitis", "Reformų partija"), ("c", "Rūta Mockutė", null)], n => "Nr. " + n);
        names.Select(n => n.Label).ShouldBe(["Jonas Petraitis (Reformų partija, Nr. 1)", "Jonas Petraitis (Reformų partija, Nr. 2)", "Rūta Mockutė"]);
        DebateSpeakerNames.KeyOf(names, "Rasa Nesantė").ShouldBe("name:Rasa Nesantė");
    }
}
