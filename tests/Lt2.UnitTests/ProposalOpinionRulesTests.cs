using Lt2.Parliament.Domain;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.33.2 (owner, 2026-12-23): which proposal a line of the main committee's conclusion is on, told from the MPs it names
/// and the day; whatever could be on another proposal says nothing. The forms are the conclusions' own, the names invented.
/// </summary>
public sealed class ProposalOpinionRulesTests
{
    private static readonly DateOnly Dated = new(2026, 11, 13);
    private const string Conclusion = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/isvada";

    private int _next;

    private ProposalToSettle By(DateOnly registered, params string[] authors) =>
        new(Guid.NewGuid(), Guid.Empty, registered, "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + (++_next).ToString("x32", null), authors);

    private static ConclusionOpinion Line(string makers, string? opinion, string? part = null, DateOnly? on = null) =>
        new() { Makers = makers, ProposedOn = on ?? Dated, Part = part, Opinion = opinion };

    private static IReadOnlyDictionary<Guid, ProposalOpinionFact> Opinions(IReadOnlyCollection<ProposalToSettle> listed, params ConclusionOpinion[] lines) =>
        ProposalOpinionRules.Opinions(listed, [(Conclusion, lines)]);

    [Theory]
    [InlineData("Seimo narys Jonas Petraitis")]
    [InlineData("Seimo narys J.Petraitis")]
    [InlineData("LR Seimo narys J. Petraitis")]
    public void A_line_naming_the_mp_in_full_or_by_the_initial_is_on_their_proposal(string makers)
    {
        var (proposal, other) = (By(Dated, "Jonas Petraitis"), By(Dated, "Ona Jonaitienė"));

        var opinion = Opinions([proposal, other], Line(makers, "rejected", "5 straipsnis")).ShouldHaveSingleItem();
        opinion.Key.ShouldBe(proposal.Id);
        opinion.Value.Parts.ShouldBe([new ProposalOpinionPart("rejected", null)], "its only line speaks of the whole");
        opinion.Value.Url.ShouldBe(Conclusion);
    }

    /// <summary>A conclusion gives the day on the document; it may be registered the next working day, never before.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(-1, false)]
    public void A_proposal_is_registered_on_its_day_or_up_to_three_days_later(int days, bool told) =>
        Opinions([By(Dated.AddDays(days), "Jonas Petraitis")], Line("Seimo narys J.Petraitis", "accepted")).Count.ShouldBe(told ? 1 : 0);

    [Fact]
    public void Lines_on_the_articles_of_one_proposal_give_each_its_own_opinion_and_one_article_judged_both_ways_is_in_part()
    {
        var proposal = By(Dated.AddDays(1), "Ona Jonaitienė", "Jonas Petraitis");
        const string Makers = "Seimo nariai Ona Jonaitienė, Jonas Petraitis";

        Opinions([proposal],
                Line(Makers, "rejected"), Line(Makers, "accepted", "2 straipsnis"), Line(Makers, "rejected", "2 straipsnis"), Line(Makers, "accepted", "4 straipsnis"))[proposal.Id]
            .Parts.ShouldBe([new("partly", "2 straipsnis"), new("accepted", "4 straipsnis"), new("rejected", "other")], "what names no article comes last");
        Opinions([proposal], Line(Makers, "partly", "2 straipsnis"), Line(Makers, "partly", "3 straipsnis"))[proposal.Id].Parts.ShouldBe([new("partly", null)]);
        Opinions([proposal], Line(Makers, "partly", "2 straipsnis"), Line(Makers, null, "3 straipsnis")).ShouldBeEmpty("a wording nobody knows is a doubt");
    }

    /// <summary>Two proposals of one MP on one day: told only when every line says the same, and there is one for each.</summary>
    [Fact]
    public void A_line_that_may_be_on_either_of_two_proposals_says_nothing_unless_all_say_the_same()
    {
        ProposalToSettle[] two = [By(Dated, "Jonas Petraitis"), By(Dated, "Jonas Petraitis")];
        const string Makers = "Seimo narys Jonas Petraitis";

        Opinions(two, Line(Makers, "rejected", "3 straipsnis")).ShouldBeEmpty();
        Opinions(two, Line(Makers, "rejected", "3 straipsnis"), Line(Makers, "accepted", "5 straipsnis")).ShouldBeEmpty();
        Opinions(two, Line(Makers, "rejected", "3 straipsnis"), Line(Makers, "rejected", "3 straipsnis")).Count.ShouldBe(2);

        // Dated a day apart: the earlier line may be on either.
        Opinions([By(Dated, "Jonas Petraitis"), By(Dated.AddDays(1), "Jonas Petraitis")], Line(Makers, "rejected"), Line(Makers, "accepted", on: Dated.AddDays(1))).ShouldBeEmpty();
    }

    [Fact]
    public void Some_of_many_makers_named_with_and_others_is_the_proposal_made_by_more()
    {
        var (alone, together) = (By(Dated, "Jonas Petraitis", "Ona Jonaitienė"), By(Dated, "Marius Ąžuolaitis", "Ona Jonaitienė", "Jonas Petraitis"));

        Opinions([alone, together], Line("Seimo nariai J.Petraitis, O.Jonaitienė ir kt.", "rejected")).Keys.ShouldBe([together.Id]);
        Opinions([alone], Line("Seimo nariai J.Petraitis, O.Jonaitienė ir kt.", "rejected")).ShouldBeEmpty("a proposal of more MPs is not listed");
        Opinions([together], Line("Seimo narys J.Petraitis", "rejected")).Keys.ShouldBe([together.Id], "a line may leave names out");
        Opinions([alone, together], Line("Seimo nariai J.Petraitis ir O.Jonaitienė", "rejected")).Keys.ShouldBe([alone.Id]);
        Opinions([alone], Line("Seimo narių grupė", "rejected")).ShouldBeEmpty("nobody is named");
    }

    [Fact]
    public void Of_two_conclusions_the_later_counts()
    {
        var proposal = By(Dated, "Jonas Petraitis");
        IReadOnlyList<ConclusionOpinion> Said(string? opinion) => [Line("Seimo narys J.Petraitis", opinion)];

        ProposalOpinionRules.Opinions([proposal], [("pirma", Said("rejected")), ("antra", Said("accepted"))])[proposal.Id]
            .ShouldSatisfyAllConditions(o => o.Url.ShouldBe("antra"), o => o.Parts.Single().Opinion.ShouldBe("accepted"));
        ProposalOpinionRules.Opinions([proposal], [("pirma", Said("rejected")), ("antra", Said(null))]).ShouldBeEmpty();
    }

    /// <summary>A later conclusion whose lines may be on either of two proposals takes the earlier opinion away, and leaves the others'.</summary>
    [Fact]
    public void A_later_conclusion_in_doubt_takes_the_earlier_opinion_away()
    {
        var (first, second, other) = (By(Dated, "Jonas Petraitis"), By(Dated.AddDays(1), "Jonas Petraitis"), By(Dated, "Ona Jonaitienė"));
        ConclusionOpinion[] earlier = [Line("Seimo narys J.Petraitis", "accepted", on: Dated.AddDays(-3)), Line("Seimo narė O.Jonaitienė", "rejected")];
        ConclusionOpinion[] later = [Line("Seimo narys J.Petraitis", "rejected"), Line("Seimo narys J.Petraitis", "accepted", on: Dated.AddDays(1))];

        ProposalOpinionRules.Opinions([first, second, other], [("pirma", earlier)]).Keys.ShouldBe([first.Id, other.Id], ignoreOrder: true);
        ProposalOpinionRules.Opinions([first, second, other], [("pirma", earlier), ("antra", later)]).ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(o => o.Key.ShouldBe(other.Id), o => o.Value.Url.ShouldBe("pirma"));
    }
}
