using System.Reflection;
using Bunit;
using Bunit.TestDoubles;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.33.1, 8.33.2: the bill page's proposals, closed at first with how many and how much support; "Palaikau" and taking it
/// back in place; the consent asked first; and the line beside each side's number, which follows the reader's own press.
/// </summary>
public sealed class BillProposalsTests : BunitContext
{
    private const string Bill = "XVP-0412";
    private static readonly Guid First = Guid.Parse("0193a1b2-0000-7000-8000-0000000000e1");
    private static readonly Guid Second = Guid.Parse("0193a1b2-0000-7000-8000-0000000000e2");

    private readonly ApiFake _parliament;
    private readonly ApiFake _proposals;
    private readonly ApiFake _appeals;
    private readonly ApiFake _me;
    private readonly BunitAuthorizationContext _account;

    public BillProposalsTests()
    {
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        _me = MeFakes.Add(Services);
        _parliament = Fake<IParliamentApi>();
        _proposals = Fake<IProposalsApi>();
        _appeals = Fake<IAppealsApi>();
        Fake<IMyBillsApi>();
        Fake<IModerationApi>();
        _account = AddAuthorization();
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    private ApiFake Fake<T>()
        where T : class
    {
        var api = DispatchProxy.Create<T, ApiFake>();
        Services.AddSingleton(api);
        return (ApiFake)(object)api;
    }

    private static BillProposalResponse Proposal(Guid id, string? title, int supporters = 0, int? against = null) =>
        new(id, new DateOnly(2026, 11, 10), Bill, "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/pavyzdys", false, [new ProposalAuthorResponse("Ona Jonaitienė", null)], null)
        {
            Title = title, Text = title is null ? null : "Kas keistųsi.", Source = title is null ? null : "ai", Supporters = supporters, Against = against,
        };

    private static BillProposalsResponse Page(int supporters = 1240, SideProposalResponse? against = null) =>
        new([Proposal(First, "Mažesnis tarifas parduodant šeimos verslą", supporters, 310), Proposal(Second, null)], 2) { Support = supporters, Against = against };

    private static ApiResult<MyBillRecordResponse> Mine(bool consent, params Guid[] supported) =>
        ApiResult<MyBillRecordResponse>.Ok(new MyBillRecordResponse(null, [], null, [], null, consent) { SupportedProposals = supported });

    private IRenderedComponent<BillProposals> Section(BillProposalsResponse? page = null) =>
        Render<BillProposals>(p => p.Add(c => c.Number, Bill).Add(c => c.Proposals, page ?? Page()));

    [Fact]
    public void Under_the_rows_a_sentence_says_that_an_AI_wrote_the_texts_while_one_shown_is_its_own()
    {
        Section().Find("#proposals-source").TextContent.Trim().ShouldStartWith("Pasiūlymų pavadinimus ir aprašymus sukūrė DI. Pranešti apie klaidą");
        Section(new([Proposal(First, "Mažesnis tarifas") with { Source = "moderator" }], 1)).Find("#proposals-source").TextContent.ShouldNotContain("DI");
    }

    private static readonly Guid Argument = Guid.Parse("0193a1b2-0000-7000-8000-0000000000a1");
    private static readonly Guid Comment = Guid.Parse("0193a1b2-0000-7000-8000-0000000000c1");

    private static ProposalMentionResponse Mention(string kind, Guid id, string excerpt) =>
        new(kind, id, new Lt2.Api.Contracts.Comments.CommentAuthorResponse("person", "Rūta Mockutė", null, null, null), excerpt, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));

    /// <summary>
    /// Design 8.33.7: under a proposal, how many arguments and comments name it, closed at first, each a link to its place in the
    /// discussion; nothing under one nobody names; "Rodyti daugiau" brings them all in place, and the caller's own text naming one
    /// is there at once.
    /// </summary>
    [Fact]
    public void The_texts_that_name_a_proposal_are_listed_under_it()
    {
        SignedIn();
        _appeals.On("GetMineAsync", Mine(consent: true));
        var argument = Mention("argument", Argument, "Vienkartinis pardavimas nėra nuolatinės pajamos.");
        var comment = Mention("comment", Comment, "Gal pakaktų penkerių metų?");
        BillProposalsResponse With(params ProposalMentionResponse[] latest) => new(
            [Proposal(First, "Mažesnis tarifas") with { Mentions = new ProposalMentionsResponse(1, 1, latest) }, Proposal(Second, "Didesnė riba")], 2) { Described = 2 };
        var section = Section(With(comment));

        var list = section.Find($"#proposal-mentions-{First}");
        list.HasAttribute("open").ShouldBeFalse();
        list.QuerySelector("summary")!.TextContent.ShouldBe("Aptariama argumentuose (1) ir komentaruose (1)");
        var link = list.QuerySelector("li a")!;
        (link.TextContent, link.GetAttribute("href")).ShouldBe(("„Gal pakaktų penkerių metų?“", $"/seimas/{Bill}?komentaras={Comment:N}#comment-{Comment:N}"));
        list.QuerySelector("li")!.TextContent.ShouldContain("Rūta Mockutė · komentaras · 2026-12-01");
        section.FindAll($"#proposal-mentions-{Second}").ShouldBeEmpty();
        var more = section.Find($"#proposal-mentions-more-{First}");
        more.GetAttribute("href").ShouldBe($"/seimas/{Bill}?pasiulymas={First:N}#proposal-{First}", "it works without JavaScript too");

        _parliament.On("GetBillProposalsAsync", ApiResult<BillProposalsResponse>.Ok(With(comment, argument)));
        more.Click();
        section.WaitForAssertion(() => section.FindAll($"#proposal-mentions-{First} li a").Select(a => a.GetAttribute("href"))
            .ShouldContain($"/seimas/{Bill}?argumentas={Argument:N}#reason-{Argument}"));
        _parliament.Arguments[^1][2].ShouldBe(First);
        section.FindAll($"#proposal-mentions-more-{First}").ShouldBeEmpty();

        var state = Services.GetRequiredService<MyBillState>();
        state.OffersProposals(Bill).ShouldBeTrue("the writing boxes offer to name one");
        _parliament.Calls.Clear();
        section.InvokeAsync(() => state.TellProposalNamed(Bill));
        section.WaitForAssertion(() => _parliament.Calls.ShouldContain("GetBillProposalsAsync"));
    }

    /// <summary>Design 8.33.7: a link to one proposal serves the section opened, that proposal's row marked, and the decided ones opened when it is among them.</summary>
    [Fact]
    public void The_proposal_an_address_names_is_marked_in_an_opened_section()
    {
        var page = new BillProposalsResponse([Proposal(First, "Mažesnis tarifas")], 1) { Decided = [Proposal(Second, "Didesnė riba")], DecidedTotal = 1, Described = 2 };
        var section = Render<BillProposals>(p => p.Add(c => c.Number, Bill).Add(c => c.Proposals, page).Add(c => c.Opened, true).Add(c => c.Linked, Second));

        section.Find("#proposals-details").HasAttribute("open").ShouldBeTrue();
        section.Find("#proposals-decided").HasAttribute("open").ShouldBeTrue();
        section.Find($"#proposal-{Second}").ClassList.ShouldContain("tl-item--linked");
        section.Find($"#proposal-{First}").ClassList.ShouldNotContain("tl-item--linked");
        Section(page).Find("#proposals-decided").HasAttribute("open").ShouldBeFalse();
    }

    private void SignedIn() => _account.SetAuthorized("member@pavyzdys.test");

    [Fact]
    public void The_section_is_closed_at_first_and_says_how_many_how_much_support_and_the_most_supported_one()
    {
        var section = Section();

        section.Find("#proposals-details").HasAttribute("open").ShouldBeFalse();
        section.Find("#proposals-summary").TextContent.ShouldBe("Svarstomi pasiūlymai: 2 · palaikymų iš viso: 1\u00A0240");
        section.Find("#proposals-top").TextContent.ShouldBe("Labiausiai palaikomas: Mažesnis tarifas parduodant šeimos verslą");
        section.Find($"#proposal-count-{First}").TextContent.ShouldBe("1\u00A0240 palaiko, iš jų 310 prašo balsuoti prieš projektą");
        section.Find($"#proposal-{First} .tl-item__side a").GetAttribute("href")!.ShouldStartWith("/prisijungti");
        section.FindAll($"#proposal-{Second} .tl-item__side a, #proposal-{Second} button").ShouldBeEmpty("nobody supports what the page cannot explain");
        section.Find($"#proposal-{Second}").TextContent.ShouldContain("palaikyti šio pasiūlymo negalima");
    }

    [Fact]
    public void Palaikau_shows_the_new_count_the_sum_and_the_line_beside_the_sides_number_in_place()
    {
        SignedIn();
        _appeals.On("GetMineAsync", Mine(consent: true));
        _proposals.On("SupportAsync", ApiResult<ProposalSupportResponse>.Ok(new ProposalSupportResponse(1241, 311)));
        _proposals.On("WithdrawAsync", ApiResult<ProposalSupportResponse>.Ok(new ProposalSupportResponse(1240, 310)));
        _parliament.On("GetBillProposalsAsync", ApiResult<BillProposalsResponse>.Ok(Page(1241, new SideProposalResponse(First, "Mažesnis tarifas parduodant šeimos verslą", true, 311))));
        var line = Render<SideProposalLine>(p => p.Add(c => c.BillNumber, Bill).Add(c => c.Side, "against")
            .Add(c => c.Given, new SideProposalResponse(First, "Mažesnis tarifas parduodant šeimos verslą", true, 310)));
        line.Markup.ShouldContain("iš jų 310 palaiko pasiūlymą");
        line.Find("a").GetAttribute("href").ShouldBe("/seimas/XVP-0412?pasiulymai=5#proposals-list");
        var section = Section();
        var button = section.Find($"#support-{First}");
        button.GetAttribute("aria-pressed").ShouldBe("false");

        button.Click(new MouseEventArgs { Detail = 1 });

        section.WaitForAssertion(() => section.Find($"#support-{First}").GetAttribute("aria-pressed").ShouldBe("true"));
        section.Find($"#support-{First}").ClassName.ShouldBe("btn btn--plain", "an outline pressed or not, never the full fill (owner, 2026-12-29)");
        section.Find($"#proposal-count-{First}").TextContent.ShouldBe("1\u00A0241 palaiko, iš jų 311 prašo balsuoti prieš projektą");
        section.Find("#proposals-summary").TextContent.ShouldEndWith("palaikymų iš viso: 1\u00A0241");
        line.WaitForAssertion(() => line.Markup.ShouldContain("iš jų 311 palaiko pasiūlymą"));

        section.Find($"#support-{First}").Click(new MouseEventArgs { Detail = 1 });

        section.WaitForAssertion(() => section.Find($"#support-{First}").GetAttribute("aria-pressed").ShouldBe("false"));
        _proposals.Calls.ShouldContain("WithdrawAsync");
    }

    /// <summary>The closed section names the most supported one as it is after the reader's own press, though the rows keep their order.</summary>
    [Fact]
    public void The_closed_section_names_the_most_supported_one_now()
    {
        SignedIn();
        _appeals.On("GetMineAsync", Mine(consent: true, First));
        _proposals.On("WithdrawAsync", ApiResult<ProposalSupportResponse>.Ok(new ProposalSupportResponse(0, null)));
        _proposals.On("SupportAsync", ApiResult<ProposalSupportResponse>.Ok(new ProposalSupportResponse(1, null)));
        BillProposalResponse[] rows = [Proposal(First, "Mažesnis tarifas", 1), Proposal(Second, "Didesnė riba")];
        var section = Section(new BillProposalsResponse(rows, 2) { Support = 1 });
        section.Find("#proposals-top").TextContent.ShouldEndWith("Mažesnis tarifas");

        _parliament.On("GetBillProposalsAsync", ApiResult<BillProposalsResponse>.Ok(new BillProposalsResponse([Proposal(First, "Mažesnis tarifas")], 2)));
        section.Find($"#support-{First}").Click(new MouseEventArgs { Detail = 1 });

        section.WaitForAssertion(() => section.FindAll("#proposals-top").ShouldBeEmpty("nobody supports any"));
        section.Find("#proposals-summary").TextContent.ShouldBe("Svarstomi pasiūlymai: 2");

        _parliament.On("GetBillProposalsAsync", ApiResult<BillProposalsResponse>.Ok(new BillProposalsResponse([Proposal(Second, "Didesnė riba", 1)], 2) { Support = 1 }));
        section.Find($"#support-{Second}").Click(new MouseEventArgs { Detail = 1 });

        section.WaitForAssertion(() => section.Find("#proposals-top").TextContent.ShouldBe("Labiausiai palaikomas: Didesnė riba"));
        section.FindAll(".tl-items > li, [id^='support-']").First(e => e.Id?.StartsWith("support-", StringComparison.Ordinal) == true).Id
            .ShouldBe($"support-{First}", "the rows stay where they are");
    }

    [Fact]
    public void Without_the_positions_consent_the_dialog_opens_and_confirming_it_supports()
    {
        SignedIn();
        _appeals.On("GetMineAsync", Mine(consent: false));
        _me.On("GivePositionConsentAsync", ApiResult.Ok());
        _proposals.On("SupportAsync", ApiResult<ProposalSupportResponse>.Ok(new ProposalSupportResponse(1241, null)));
        _parliament.On("GetBillProposalsAsync", ApiResult<BillProposalsResponse>.Ok(Page()));
        var section = Section();

        section.Find($"#support-{First}").Click(new MouseEventArgs { Detail = 1 });

        var prefix = $"#proposal-{First}-consent";
        section.Find(prefix + "-submit").TextContent.ShouldBe("Sutinku ir palaikau");
        _proposals.Calls.ShouldNotContain("SupportAsync");
        section.Find(prefix + "-check").Change(true);
        section.Find(prefix + "-submit").Click();
        section.WaitForAssertion(() => _proposals.Calls.ShouldContain("SupportAsync"));
        section.WaitForAssertion(() => section.FindAll(prefix + "-submit").ShouldBeEmpty());
    }

    [Fact]
    public void A_line_with_too_few_to_tell_is_not_there()
    {
        Render<SideProposalLine>(p => p.Add(c => c.BillNumber, Bill).Add(c => c.Side, "for")).Markup.Trim().ShouldBeEmpty();
    }

    [Fact]
    public void Decided_proposals_keep_their_counts_and_have_no_button()
    {
        SignedIn();
        var section = Section(new BillProposalsResponse([], 0) { Decided = [Proposal(First, "Mažesnis tarifas", 12)], DecidedTotal = 1 });

        section.Find("#proposals-summary").TextContent.ShouldBe("Seimas svarstė pasiūlymų: 1");
        section.Find($"#proposal-count-{First}").TextContent.ShouldBe("12 palaikė");
        section.FindAll($"#support-{First}").ShouldBeEmpty();
    }

    [Fact]
    public void What_the_Seimas_decided_stands_beside_the_day_with_its_vote_and_one_nobody_knows_of_says_so()
    {
        BillProposalResponse[] decided =
        [
            Proposal(First, "Mažesnis tarifas") with { Decisions = [new("rejected", null, new DateOnly(2026, 11, 20), -61213)] },
            Proposal(Second, "Didesnė riba") with { Decisions = [new("accepted", "3 straipsnis", new DateOnly(2026, 11, 20), null), new("partly", "5 straipsnis", new DateOnly(2026, 11, 20), -61214)] },
        ];
        var open = Proposal(Guid.Parse("0193a1b2-0000-7000-8000-0000000000e3"), "Vėlesnė pradžia") with { ConsideredOn = new DateOnly(2026, 11, 20) };
        var section = Section(new BillProposalsResponse([open], 1) { Decided = decided, DecidedTotal = 2 });

        var rejected = section.Find($"#proposal-{First} a.tag");
        (rejected.TextContent, rejected.GetAttribute("href")).ShouldBe(("atmestas", "/seimas/balsavimai/-61213"));
        section.FindAll($"#proposal-{Second} .row .tag").Skip(1).Select(t => t.TextContent).ShouldBe(["Seimas pritarė: 3 straipsnis", "Seimas iš dalies pritarė: 5 straipsnis"]);
        section.Find($"#proposal-considered-{open.Id}").TextContent.ShouldBe("Ar šis pasiūlymas įtrauktas į projektą, balsavimų duomenys nerodo.");
        section.Find($"#proposal-{open.Id} .row #proposal-considered-on-{open.Id}").TextContent.ShouldBe("Projektas svarstytas 2026-11-20", "beside the day, as a decision's tag");
    }

    /// <summary>Owner, 2026-12-23: refused at Svarstymas it is still open, and the page says how it can come back; the committee's opinion stands as one.</summary>
    [Fact]
    public void One_the_Seimas_refused_can_still_be_supported_and_the_committees_opinion_is_shown_until_the_Seimas_decides()
    {
        SignedIn();
        _appeals.On("GetMineAsync", Mine(consent: true));
        var refused = Proposal(First, "Mažesnis tarifas") with
        {
            Decisions = [new("rejected", null, new DateOnly(2026, 11, 20), -61213)],
            Opinion = new([new("rejected", null)], "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/isvada"),
        };
        var judged = Proposal(Second, "Didesnė riba") with
        {
            Opinion = new([new("accepted", "4 straipsnis"), new("rejected", "5 straipsnis"), new("rejected", "other")], "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/isvada"),
        };
        var section = Section(new BillProposalsResponse([refused, judged], 2));

        section.Find($"#proposal-{First} a.tag").TextContent.ShouldBe("Seimas nepritarė");
        section.Find($"#proposal-again-{First}").TextContent.ShouldContain("bent penktadalis Seimo narių");
        section.Find($"#support-{First}").ShouldNotBeNull();
        section.FindAll($"#proposal-opinion-{First}").ShouldBeEmpty("the Seimas has said more");
        section.Find($"#proposal-opinion-{Second}").TextContent.ShouldBe("Pagrindinio komiteto nuomonė: pritarti (4 straipsnis), nepritarti (5 straipsnis, kita dalis)");
        section.FindAll($"#proposal-again-{Second}").ShouldBeEmpty();
    }

    /// <summary>Owner, 2026-12-23: Back to the page from a further row still has that row, since the address says how many are shown.</summary>
    [Fact]
    public void Showing_more_puts_the_number_in_the_address()
    {
        _parliament.On("GetBillProposalsAsync", ApiResult<BillProposalsResponse>.Ok(new BillProposalsResponse([Proposal(First, "Mažesnis tarifas"), Proposal(Second, "Didesnė riba")], 2)));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/seimas/XVP-0412?kalbos=visos#debates");
        var section = Section(new BillProposalsResponse([Proposal(First, "Mažesnis tarifas")], 2));

        section.Find("#proposals-more").Click(new MouseEventArgs { Detail = 1 });

        section.WaitForAssertion(() => section.FindAll("#proposals-open > li").Count.ShouldBe(2));
        section.WaitForAssertion(() => JSInterop.Invocations["history.replaceState"].Single().Arguments[2].ShouldBe("/seimas/XVP-0412?kalbos=visos&pasiulymai=55", "what another part of the page put there stays"));
    }

    /// <summary>Design 8.33.3 (owner, 2026-12-23): with nothing left to describe, the committee's conclusion is still looked up and the rows read again.</summary>
    [Fact]
    public void A_moderator_has_the_committees_conclusion_looked_up_when_every_proposal_is_described()
    {
        SignedIn();
        _appeals.On("GetMineAsync", Mine(consent: true));
        var page = new BillProposalsResponse([Proposal(First, "Mažesnis tarifas")], 1);
        var after = new BillProposalsResponse([Proposal(First, "Mažesnis tarifas") with { Opinion = new ProposalOpinionResponse([new ProposalOpinionPartResponse("rejected", null)], "https://e-seimas.lrs.lt/x") }], 1);
        _parliament.On("GetBillProposalsAsync", ApiResult<BillProposalsResponse>.Ok(after));
        _proposals.On("LookUpConclusionsAsync", ApiResult<BillConclusionsResponse>.Ok(new BillConclusionsResponse(1, 1)));
        var section = Render<BillProposals>(p => p.Add(c => c.Number, Bill).Add(c => c.Proposals, page).Add(c => c.Moderator, true));

        section.Find("#proposals-ai-all").Click();

        section.WaitForAssertion(() => section.Markup.ShouldContain("Visi šio projekto pasiūlymai jau aprašyti. Perskaityta pagrindinio komiteto išvadų: 1 iš 1."));
        section.Find($"#proposal-opinion-{First}").TextContent.ShouldContain("nepritarti");
        _proposals.Calls.ShouldNotContain("DescribeByAiAsync");

        _proposals.On("LookUpConclusionsAsync", ApiResult<BillConclusionsResponse>.Ok(new BillConclusionsResponse(0, 0)));
        section.Find("#proposals-ai-all").Click();
        section.WaitForAssertion(() => section.Markup.ShouldContain("Pagrindinio komiteto išvados e. Seime nerasta."));
    }

    /// <summary>"Parengti su DI" of one proposal looks up the bill's conclusions too; a description that fails says why all the same.</summary>
    [Fact]
    public void One_proposals_ask_looks_up_the_bills_conclusions_with_it()
    {
        SignedIn();
        _appeals.On("GetMineAsync", Mine(consent: true));
        _parliament.On("GetBillProposalsAsync", ApiResult<BillProposalsResponse>.Ok(Page()));
        _proposals.On("DescribeByAiAsync", ApiResult.Fail(new ApiProblem { Code = "proposal-ai.not-enough", Detail = "Neaišku." }));
        _proposals.On("LookUpConclusionsAsync", ApiResult<BillConclusionsResponse>.Ok(new BillConclusionsResponse(1, 1)));
        var section = Render<BillProposals>(p => p.Add(c => c.Number, Bill).Add(c => c.Proposals, Page()).Add(c => c.Moderator, true));

        section.Find($"#describe-ai-{Second}").Click();

        section.WaitForAssertion(() => section.Markup.ShouldContain("Neaišku."));
        _proposals.Calls.ShouldContain("LookUpConclusionsAsync");
        section.WaitForAssertion(() => _parliament.Calls.ShouldContain("GetBillProposalsAsync"));
    }

    /// <summary>Design 8.33.3: one after another, the decided ones too; a refusal of one proposal alone does not stop the round, the day's number does.</summary>
    [Fact]
    public void A_moderator_has_every_undescribed_proposal_described_and_is_told_what_is_left_and_why()
    {
        SignedIn();
        _appeals.On("GetMineAsync", Mine(consent: true));
        var third = Guid.Parse("0193a1b2-0000-7000-8000-0000000000e3");
        var page = Page() with { Decided = [Proposal(third, null), Proposal(Guid.NewGuid(), null) with { Withdrawn = true }], DecidedTotal = 2 };
        _parliament.On("GetBillProposalsAsync", ApiResult<BillProposalsResponse>.Ok(page));
        ApiResult Refused(string code, string why) => ApiResult.Fail(new ApiProblem { Code = code, Detail = why });
        _proposals.On("DescribeByAiAsync", Refused("proposal-ai.not-enough", "Neaišku."));
        _proposals.On("LookUpConclusionsAsync", ApiResult<BillConclusionsResponse>.Fail(new ApiProblem { Code = "conclusions.not-fetched", Detail = "Išvados nepateiktos." }));
        var section = Render<BillProposals>(p => p.Add(c => c.Number, Bill).Add(c => c.Proposals, page).Add(c => c.Moderator, true));
        section.FindAll($"#describe-ai-{First}").ShouldBeEmpty("it has a description");
        section.Find($"#describe-ai-{Second}").TextContent.ShouldBe("Parengti su DI");

        section.Find("#proposals-ai-all").Click();

        section.WaitForAssertion(() => section.Markup.ShouldContain("Aprašyta pasiūlymų: 0 iš 2."));
        section.Markup.ShouldContain("Paskutinė priežastis: Neaišku. Išvados nepateiktos.");
        _proposals.Calls.Count(c => c == "DescribeByAiAsync").ShouldBe(2, "the withdrawn one is left out");

        _proposals.On("DescribeByAiAsync", Refused("proposal-ai.limit", "Skaičius išnaudotas."));
        section.Find("#proposals-ai-all").Click();
        section.WaitForAssertion(() => section.Markup.ShouldContain("Paskutinė priežastis: Skaičius išnaudotas."));
        _proposals.Calls.Count(c => c == "DescribeByAiAsync").ShouldBe(3, "nothing more is asked that day");
    }
}
