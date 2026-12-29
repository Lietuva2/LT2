using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Client;
using Lt2.Web.Client.Parliament;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.29.5 (owner, 2026-12-27): what was said about a bill in the Seimas, closed at first with how much there is, read only when
/// asked for, each debate under its vote, the latest first; a visitor's link leads to the page with them.
/// </summary>
public sealed class BillDebatesTests : BunitContext
{
    private const string Bill = "XVP-0412";
    private static readonly BillDebatesSummaryResponse Summary = new(2, 3, "consideration", new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));

    private readonly ApiFake _parliament;

    public BillDebatesTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        var api = DispatchProxy.Create<IParliamentApi, ApiFake>();
        Services.AddSingleton(api);
        _parliament = (ApiFake)(object)api;
        AddAuthorization();
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/seimas/{Bill}?pasiulymai=25");
    }

    private static DebateSpeakerResponse Speaker(string key, string name, string column, string text) =>
        new(key, null, name, null, null, column, DebatePlaceBases.Motive, null, column, text, 1);

    private static BillDebateResponse Debate(long vote, string stage, int day, string name, params DebateSpeakerResponse[] speakers)
    {
        var at = new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero);
        return new(new VoteLink(vote, at, name, VoteKinds.StageResult, stage, false, true, null), name, new VoteTotalsResponse(71, 20, 10, 101, 141),
            new DebateResponse(at.AddMinutes(-20), at, "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/bandymas", "ai", at, speakers));
    }

    private static readonly BillDebatesResponse Said = new(
    [
        Debate(-2, "consideration", 17, "Pritarta – dėl pritarimo po svarstymo", Speaker("mp:1", "Jonas Petraitis", "against", "Sakė, kad pataisa naudinga ne visiems.")),
        Debate(-1, "presentation", 3, "Pritarta – dėl pritarimo po pateikimo", Speaker("mp:1", "Jonas Petraitis", "against", "Klausė, kiek tai kainuos."), Speaker("mp:2", "Ona Jonaitienė", "for", "Pristatė pataisą.")),
    ]);

    private IRenderedComponent<BillDebates> Section(BillDebatesResponse? given = null) =>
        Render<BillDebates>(p => p.Add(c => c.Number, Bill).Add(c => c.Summary, Summary).Add(c => c.Debates, given));

    /// <summary>Owner, 2026-12-29: whoever presented the item goes first, wherever they stand among the speakers; several in the order they spoke.</summary>
    [Fact]
    public void The_presenters_go_first_then_the_sides_then_the_others()
    {
        var section = Section(new([Debate(-1, "consideration", 17, "Pritarta – dėl pritarimo po svarstymo",
            Speaker("mp:1", "Jonas Petraitis", "against", "Sakė, kad pataisa naudinga ne visiems."),
            Speaker("mp:3", "Asta Pušinskienė", "other", "Klausė, kada įsigalios."),
            Speaker("name:Rūta Mockutė", "Rūta Mockutė", "presenter", "Pristatė pataisą."),
            Speaker("mp:2", "Ona Jonaitienė", "for", "Pritarė."),
            Speaker("name:Marius Ąžuolaitis", "Marius Ąžuolaitis", "presenter", "Pristatė komiteto išvadą."))]));

        section.FindAll("article article .statement__name").Select(n => n.TextContent)
            .ShouldBe(["Rūta Mockutė", "Marius Ąžuolaitis", "Ona Jonaitienė", "Jonas Petraitis", "Asta Pušinskienė"]);
        section.FindAll("article h4").Select(h => h.TextContent.Trim()).ShouldBe(["Pristatė", "Už", "Prieš", "Kiti kalbėtojai"]);
        section.FindAll(".debate__apart").Count.ShouldBe(2, "the sides and the others stand apart from what is above them");
    }

    [Fact]
    public void Speakers_who_neither_presented_nor_took_a_side_stand_without_a_heading()
    {
        var section = Section(new([Debate(-1, "consideration", 17, "Pritarta bendru sutarimu", Speaker("mp:3", "Asta Pušinskienė", "other", "Klausė, kada įsigalios."))]));

        section.Find("#debate--1-other").TextContent.ShouldContain("Klausė, kada įsigalios.");
        section.FindAll("article h4").ShouldBeEmpty();
        section.FindAll(".debate__apart").ShouldBeEmpty();
    }

    [Fact]
    public void The_closed_section_says_how_much_there_is_and_reads_nothing()
    {
        var section = Section();

        section.Find("#debates-summary").TextContent.ShouldBe("Balsavimai su kalbomis: 2 · kalbų santraukos: 3");
        section.Find("#debates-latest").TextContent.ShouldBe("Vėliausias: Svarstymas, 2026-12-17");
        section.FindAll("#debates-details").ShouldBeEmpty();
        section.Find("#debates-show").GetAttribute("href").ShouldBe($"/seimas/{Bill}?pasiulymai=25&kalbos=visos#debates", "it works without JavaScript too");
        _parliament.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void Asked_for_they_are_read_and_stand_under_their_votes_the_latest_first()
    {
        var answer = new TaskCompletionSource<ApiResult<BillDebatesResponse>>();
        _parliament.OnTask("GetBillDebatesAsync", answer.Task);
        var section = Section();

        section.Find("#debates-show").Click(new MouseEventArgs { Detail = 1 });
        section.Find("#debates-reading").ShouldNotBeNull();
        section.Find("#debates-show").Click(new MouseEventArgs { Detail = 1 });
        answer.SetResult(ApiResult<BillDebatesResponse>.Ok(Said));

        section.WaitForAssertion(() => section.Find("#debates-details").HasAttribute("open").ShouldBeTrue());
        _parliament.Calls.ShouldBe(["GetBillDebatesAsync"], "one press, one read");
        section.FindAll("#debates-reading").ShouldBeEmpty();
        section.FindAll("article.debate").Select(a => a.Id).ShouldBe(["debate--2", "debate--1"]);
        section.Find("#debate--2-vote a").GetAttribute("href").ShouldBe("/seimas/balsavimai/-2#debate");
        section.Find("#debate--2-vote").TextContent.ShouldBe("Pritarta – dėl pritarimo po svarstymo");
        section.Find("#debate--2-when").TextContent.ShouldBe("už 71 · prieš 20 · susilaikė 10 · kalbėjo 1 · 10:40–11:00");
        section.Find("#debate--2-source").TextContent.ShouldContain("Sukurta DI · žmonių neperžiūrėta");
        section.Find("#debate--2-against").TextContent.ShouldContain("Sakė, kad pataisa naudinga ne visiems.");
        section.FindAll("#debate--2-for").ShouldBeEmpty("a side nobody spoke on");
        section.Find("#debate--1-for h4").TextContent.ShouldBe("Už");
        var ids = section.FindAll("[id]").Select(e => e.Id).ToList();
        ids.ShouldBe(ids.Distinct(), "the same person speaks in several debates");
        section.WaitForAssertion(() => JSInterop.Invocations["history.replaceState"].Single().Arguments[2].ShouldBe($"/seimas/{Bill}?pasiulymai=25&kalbos=visos", "Back finds them open"));
    }

    [Fact]
    public void A_lost_read_says_so_and_can_be_asked_for_again()
    {
        _parliament.On("GetBillDebatesAsync", ApiResult<BillDebatesResponse>.Fail(new ApiProblem { Status = 503, Code = "unavailable", Detail = "Bandykite vėliau." }));
        var section = Section();

        section.Find("#debates-show").Click(new MouseEventArgs { Detail = 1 });

        section.WaitForAssertion(() => section.Markup.ShouldContain("Bandykite vėliau."));
        section.FindAll("#debates-reading").ShouldBeEmpty();
        section.FindAll("#debates-details").ShouldBeEmpty();
        JSInterop.Invocations["history.replaceState"].ShouldBeEmpty();
        _parliament.On("GetBillDebatesAsync", ApiResult<BillDebatesResponse>.Ok(Said));
        section.Find("#debates-show").Click(new MouseEventArgs { Detail = 1 });
        section.WaitForAssertion(() => section.FindAll("article.debate").Count.ShouldBe(2));
    }

    /// <summary>
    /// Design 8.29.5: the reader followed a link while the answer was on its way: the address in the bar is the next page's already, and it
    /// is not rewritten with this page's parameter.
    /// </summary>
    [Fact]
    public void An_answer_that_comes_after_a_link_was_followed_leaves_the_next_pages_address_alone()
    {
        var answer = new TaskCompletionSource<ApiResult<BillDebatesResponse>>();
        _parliament.OnTask("GetBillDebatesAsync", answer.Task);
        var section = Section();
        section.Find("#debates-show").Click(new MouseEventArgs { Detail = 1 });

        JSInterop.Setup<string?>("location.toString").SetResult("http://localhost/projektai");
        answer.SetResult(ApiResult<BillDebatesResponse>.Ok(Said));

        section.WaitForAssertion(() => section.FindAll("article.debate").Count.ShouldBe(2));
        JSInterop.Invocations["history.replaceState"].ShouldBeEmpty();
    }

    [Fact]
    public async Task Leaving_the_page_ends_the_read_and_another_bills_page_shows_nothing_of_it()
    {
        var answer = new TaskCompletionSource<ApiResult<BillDebatesResponse>>();
        _parliament.OnTask("GetBillDebatesAsync", answer.Task);
        var section = Section();
        section.Find("#debates-show").Click(new MouseEventArgs { Detail = 1 });
        var token = (CancellationToken)_parliament.Arguments.Single()[1]!;

        section.Render(p => p.Add(c => c.Number, "XVP-0533"));

        token.IsCancellationRequested.ShouldBeTrue();
        await section.InvokeAsync(() => answer.SetResult(ApiResult<BillDebatesResponse>.Ok(Said)));
        section.WaitForAssertion(() => section.FindAll("#debates-reading").ShouldBeEmpty());
        section.FindAll("article.debate").ShouldBeEmpty("the other bill's debates");
        JSInterop.Invocations["history.replaceState"].ShouldBeEmpty();

        _parliament.OnTask("GetBillDebatesAsync", new TaskCompletionSource<ApiResult<BillDebatesResponse>>().Task);
        section.Find("#debates-show").Click(new MouseEventArgs { Detail = 1 });
        section.Instance.Dispose();
        ((CancellationToken)_parliament.Arguments.Last()[1]!).IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public void An_address_that_asks_for_them_is_served_opened()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        var section = Section(Said);

        section.Find("#debates-details").HasAttribute("open").ShouldBeTrue();
        section.FindAll("article.debate").Count.ShouldBe(2);
        _parliament.Calls.ShouldBeEmpty();
    }

    /// <summary>Owner, 2026-12-28: a long debate does not bury the votes; a column that would hide one speech shows them all.</summary>
    [Theory]
    [InlineData(3, 3, null)]
    [InlineData(4, 2, "Rodyti visas kalbas (4)")]
    [InlineData(17, 2, "Rodyti visas kalbas (17)")]
    public void Of_a_long_column_the_first_two_speeches_show_and_the_rest_are_one_click_away(int speakers, int shown, string? words)
    {
        var debate = Debate(-2, "consideration", 17, "Pritarta", Enumerable.Range(1, speakers)
            .Select(n => Speaker($"mp:{n}", $"Seimo narys {n}", "for", $"Sakė {n}.")).ToArray()).Debate;
        var drawn = Render<DebateSpeakers>(p => p.Add(c => c.Debate, debate).Add(c => c.Id, "debate"));

        drawn.FindAll("article").Count.ShouldBe(speakers, "all are in the page, so a link to a speaker and a search in the page find them");
        drawn.FindAll("details.more article").Count.ShouldBe(speakers - shown);
        drawn.FindAll("#debate-for-all > summary .long-text__closed").Select(e => e.TextContent).SingleOrDefault().ShouldBe(words);
    }
}
