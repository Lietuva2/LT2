using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.33.2 (owner, 2026-12-23): what the Seimas decided on a proposal, told from the wording of its votes, which name only
/// the MPs; whatever could be on another proposal says nothing. The wordings are the Seimas's own forms with invented names.
/// </summary>
public sealed class ProposalVoteRulesTests
{
    private static readonly Guid Bill = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();
    private static readonly DateOnly Registered = new(2026, 11, 10);
    private static readonly DateOnly Considered = new(2026, 11, 20);

    private int _next;

    private ProposalToSettle By(params string[] authors) => On(Bill, Registered, authors);

    private ProposalToSettle On(Guid bill, DateOnly day, params string[] authors) =>
        new(Guid.NewGuid(), bill, day, "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + (++_next).ToString("x32", null), authors);

    private AmendmentVote Vote(string wording, BillStage stage = BillStage.Consideration, DateOnly? on = null, params Guid[] bills)
    {
        var day = on ?? Considered;
        return new AmendmentVote(-++_next, bills.Length == 0 ? [Bill] : bills, stage, day, VilniusTime.StartOf(day).AddHours(12).AddMinutes(_next), wording);
    }

    private static IReadOnlyDictionary<Guid, IReadOnlyList<ProposalDecisionFact>> Decide(IReadOnlyCollection<ProposalToSettle> listed, params AmendmentVote[] votes) =>
        ProposalVoteRules.Decisions(listed, votes, new Dictionary<Guid, DateOnly> { [Bill] = Considered });

    [Theory]
    [InlineData("Nepritarta – dėl J. Petraičio pataisos, kuriai nepritarė pagrindinis komitetas", "rejected", null)]
    [InlineData("Pritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas", "accepted", null)]
    [InlineData("Pritarta bendru sutarimu – dėl J. Petraičio pasiūlymo, kuriam pritarė pagrindinis komitetas", "accepted", null)]
    [InlineData("Pritarta – dėl J. Petraičio pataisos (visos apimties)", "accepted", null)]
    [InlineData("Pritarta – dėl J. Petraičio pataisos, kuriai iš dalies pritarė pagrindinis komitetas (pagrindinio komiteto redakcijos)", "partly", null)]
    [InlineData("Pritarta – dėl pagrindinio komiteto nuomonės dėl J. Petraičio pasiūlymo, kuriam iš dalies pritarė pagrindinis komitetas", "partly", null)]
    [InlineData("Pritarta – dėl pagrindinio komiteto nuomonės dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas", "rejected", null)]
    [InlineData("Nepritarta – dėl J. Petraičio pasiūlymo svarstymo", "rejected", null)]
    [InlineData("Nepritarta – dėl 3 straipsnio J.Petraičio pataisos, kuriai nepritarė pagrindinis komitetas", "rejected", "3 straipsnis")]
    [InlineData("Nepritarta – dėl preambulės J. Petraičio pataisos, kuriai nepritarė pagrindinis komitetas", "rejected", "preambulė")]
    [InlineData("Pritarta – dėl J. Petraičio pasiūlymo (dėl naujo 4 straipsnio), kuriam pritarė pagrindinis komitetas", "accepted", "naujas 4 straipsnis")]
    public void A_vote_on_an_mps_only_proposal_says_what_became_of_it(string wording, string outcome, string? part)
    {
        var (proposal, vote) = (By("Jonas Petraitis"), Vote(wording));

        Decide([proposal, By("Ona Jonaitienė")], vote).ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            d => d.Key.ShouldBe(proposal.Id),
            d => d.Value.ShouldBe([new ProposalDecisionFact(outcome, part, Considered, vote.Id, HeldAt: vote.HeldAt)]));
    }

    /// <summary>Owner, 2026-12-23: only what nothing can change any more settles a proposal; a refused one can be proposed again until the final vote.</summary>
    [Theory]
    [InlineData("rejected", null, false, false)]
    [InlineData("partly", null, false, false)]
    [InlineData("accepted", null, false, true)]
    [InlineData("accepted", "3 straipsnis", false, false)]
    [InlineData("rejected", null, true, true)]
    [InlineData("rejected", "3 straipsnis", true, false)]
    public void Only_a_whole_proposal_accepted_or_voted_on_at_the_adoption_is_settled(string outcome, string? part, bool atAdoption, bool settled) =>
        ProposalVoteRules.Settles([new ProposalDecisionFact(outcome, part, Considered, 1, atAdoption)]).ShouldBe(settled);

    /// <summary>A refusal of the whole where the committee took over a part, a motion on something else, and any other form.</summary>
    [Theory]
    [InlineData("Nepritarta – dėl viso J. Petraičio pasiūlymo, kuriam iš dalies pritarė pagrindinis komitetas")]
    [InlineData("Nepritarta – dėl J. Petraičio pasiūlymo skirti lėšų ligoninei, kuriam nepritarė Vyriausybė")]
    [InlineData("Nepritarta – dėl J. Petraičio pasiūlymų, kuriems nepritarė pagrindinis komitetas")]
    [InlineData("Nepritarta – dėl J. Petraičio antro pasiūlymo, kuriam nepritarė pagrindinis komitetas")]
    [InlineData("Pritarta – dėl J. Petraičio pasiūlymo svarstymo")]
    [InlineData("Pritarta – dėl pasiūlymo svarstyti J. Petraičio pataisą")]
    [InlineData("Pritarta bendru sutarimu – pasiūlymui paskirti šio projekto priėmimo datą - 2027-01-12")]
    [InlineData("Sprendimas nepriimtas – dėl J. Petraičio pasiūlymo")]
    public void A_wording_that_leaves_a_doubt_says_nothing(string wording) => Decide([By("Jonas Petraitis")], Vote(wording)).ShouldBeEmpty();

    [Fact]
    public void One_doubtful_vote_and_nothing_is_said_even_when_another_is_clear() =>
        Decide(
            [By("Jonas Petraitis")],
            Vote("Nepritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas"),
            Vote("Nepritarta – dėl J. Petraičio visos apimties pasiūlymo, kuriam iš dalies pritarė pagrindinis komitetas")).ShouldBeEmpty();

    [Fact]
    public void Each_part_voted_on_has_its_own_decision()
    {
        var proposal = By("Aldona Kirkutienė", "Eimantas Kirkutis");

        Decide([proposal],
                Vote("Nepritarta – dėl preambulės E. Kirkučio pataisos, kuriai nepritarė pagrindinis komitetas"),
                Vote("Pritarta – dėl 3 straipsnio A. Kirkutienės ir E. Kirkučio pataisos, kuriai pritarė pagrindinis komitetas"))[proposal.Id]
            .Select(d => (d.Outcome, d.Part)).ShouldBe([("rejected", "preambulė"), ("accepted", "3 straipsnis")]);
    }

    [Fact]
    public void Of_an_mps_several_proposals_the_one_made_by_exactly_those_named_is_meant()
    {
        var (alone, together) = (By("Jonas Petraitis"), By("Jonas Petraitis", "Ona Jonaitienė"));
        const string Refused = ", kuriam nepritarė pagrindinis komitetas";

        Decide([alone, together], Vote("Nepritarta – dėl J. Petraičio pasiūlymo" + Refused)).Keys.ShouldBe([alone.Id]);
        Decide([alone, together], Vote("Nepritarta – dėl O. Jonaitienės ir J. Petraičio pasiūlymo" + Refused)).Keys.ShouldBe([together.Id]);
        Decide([alone, together], Vote("Nepritarta – dėl J. Petraičio ir kitų Seimo narių pasiūlymo" + Refused)).Keys.ShouldBe([together.Id]);
    }

    /// <summary>A joint proposal the source does not list is not the MP's own one; a wording that only leaves names out still fits.</summary>
    [Fact]
    public void A_vote_naming_others_too_is_never_on_a_proposal_made_by_only_those_named()
    {
        var (alone, together) = (By("Jonas Petraitis"), By("Jonas Petraitis", "Ona Jonaitienė"));
        var joint = Vote("Pritarta – dėl J. Petraičio ir kitų Seimo narių pasiūlymo");

        Decide([alone], joint).ShouldBeEmpty();
        On([alone], joint).ShouldBeEmpty();
        Decide([alone, together], joint).Keys.ShouldBe([together.Id]);
        On([alone, together], joint)[joint.Id].Single().ProposalId.ShouldBe(together.Id);
        Decide([together], Vote("Pritarta – dėl J. Petraičio pasiūlymo, kuriam pritarė pagrindinis komitetas")).Keys.ShouldBe([together.Id]);
    }

    [Fact]
    public void A_wording_that_is_not_clear_is_a_doubt_on_every_proposal_of_the_mp()
    {
        var (alone, together) = (By("Jonas Petraitis"), By("Jonas Petraitis", "Ona Jonaitienė"));

        Decide([alone, together],
            Vote("Nepritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas"),
            Vote("Nepritarta – dėl J. Petraičio pasiūlymo skirti lėšų ligoninei, kuriam nepritarė Vyriausybė")).ShouldBeEmpty();
    }

    /// <summary>Two proposals of one MP: a single vote may be on either; two that ended alike are on both, whichever was which.</summary>
    [Fact]
    public void A_vote_that_may_be_on_either_of_two_says_nothing_until_both_ended_alike()
    {
        ProposalToSettle[] two = [By("Jonas Petraitis"), By("Jonas Petraitis")];
        AmendmentVote No(string which = "") => Vote($"Nepritarta – dėl J. Petraičio {which}pasiūlymo, kuriam nepritarė pagrindinis komitetas");

        Decide(two, No()).ShouldBeEmpty();
        Decide(two, No(), Vote("Pritarta – dėl J. Petraičio pasiūlymo, kuriam pritarė pagrindinis komitetas")).ShouldBeEmpty();
        var both = Decide(two, No(), No("antro "));
        both.Keys.ShouldBe(two.Select(p => p.Id), ignoreOrder: true);
        both.Values.ShouldAllBe(d => d.Single().Outcome == "rejected" && d.Single().VoteId == null, "which vote was on which is not known");
    }

    [Fact]
    public void A_vote_at_the_adoption_is_on_a_proposal_made_after_the_consideration_and_none_is_on_a_later_one()
    {
        var (before, after) = (On(Bill, Registered, "Jonas Petraitis"), On(Bill, Considered.AddDays(3), "Jonas Petraitis"));
        const string Wording = "Nepritarta – dėl J. Petraičio pataisos, kuriai nepritarė pagrindinis komitetas";

        Decide([before, after], Vote(Wording)).Keys.ShouldBe([before.Id]);
        Decide([before, after], Vote(Wording, BillStage.Adoption, Considered.AddDays(10))).ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(d => d.Key.ShouldBe(after.Id), d => d.Value.Single().AtAdoption.ShouldBeTrue());
        Decide([before], Vote(Wording, BillStage.Adoption, Considered.AddDays(10))).ShouldBeEmpty();
    }

    /// <summary>Design 8.18: which proposal a vote was on, told also of every earlier vote and where the outcome is in doubt.</summary>
    [Fact]
    public void The_proposal_a_vote_was_on_is_told_of_each_vote_on_it()
    {
        var proposal = By("Jonas Petraitis");
        AmendmentVote[] votes =
        [
            Vote("Nepritarta – dėl 3 straipsnio J. Petraičio pataisos, kuriai nepritarė pagrindinis komitetas"),
            Vote("Nepritarta – dėl viso J. Petraičio pasiūlymo, kuriam iš dalies pritarė pagrindinis komitetas"),
            Vote("Pritarta bendru sutarimu – pasiūlymui paskirti šio projekto priėmimo datą - 2027-01-12"),
        ];

        On([proposal, By("Ona Jonaitienė")], votes).Select(v => (v.Key, v.Value.Single())).ShouldBe(
            [(votes[0].Id, new ProposalVotedOn(proposal.Id, "3 straipsnis")), (votes[1].Id, new ProposalVotedOn(proposal.Id, null))], ignoreOrder: true);
    }

    [Fact]
    public void A_vote_that_may_have_been_on_another_proposal_names_none()
    {
        const string Refused = "Nepritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas";

        On([By("Jonas Petraitis"), By("Jonas Petraitis")], Vote(Refused), Vote(Refused)).ShouldBeEmpty("which vote was on which is not known");
        On([By("Jonas Petraitis")], Vote(Refused), Vote("Nepritarta – dėl J. Petraičio antro pasiūlymo, kuriam nepritarė pagrindinis komitetas")).ShouldBeEmpty("another one is not listed");
        On([By("Jonas Petraitis")], Vote("Nepritarta – dėl J. Petraičio pasiūlymo skirti lėšų ligoninei, kuriam nepritarė Vyriausybė")).ShouldBeEmpty("a wording the rule does not know");
        On([By("Jonas Petraitis")], Vote(Refused), Vote("Pritarta – dėl J. Petraičio pasiūlymo, kuriam pritarė pagrindinis komitetas")).ShouldBeEmpty("the two cannot be on one");
        On([By("Ona Jonaitienė")], Vote(Refused)).ShouldBeEmpty();
    }

    private static IReadOnlyDictionary<long, IReadOnlyList<ProposalVotedOn>> On(IReadOnlyCollection<ProposalToSettle> listed, params AmendmentVote[] votes) =>
        ProposalVoteRules.VotedOn(listed, votes, new Dictionary<Guid, DateOnly> { [Bill] = Considered });

    /// <summary>A vote on a group of bills may be on another bill's proposal; one document made to both is one proposal.</summary>
    [Fact]
    public void A_vote_on_several_bills_is_matched_against_the_proposals_of_all_of_them()
    {
        var (mine, others) = (By("Jonas Petraitis"), On(Other, Registered, "Jonas Petraitis"));
        var vote = Vote("Nepritarta – dėl J. Petraičio pataisos, kuriai nepritarė pagrindinis komitetas", bills: [Bill, Other]);

        Decide([mine, others], vote).ShouldBeEmpty();
        Decide([mine, others with { Url = mine.Url }], vote).Keys.ShouldBe([mine.Id, others.Id], ignoreOrder: true);
    }

    [Theory]
    [InlineData("Eimantas Kirkutis", "Kirkučio")]
    [InlineData("Eugenijus Jovaiša", "Jovaišos")]
    [InlineData("Eimantas Butkevičius", "Butkevičiaus")]
    [InlineData("Eimantas Šedvydis", "Šedvydžio")]
    [InlineData("Eglė Čmilytė-Nielsen", "Čmilytės-Nielsen")]
    [InlineData("Eglė Asanavičiūtė-Gružauskienė", "Asanavičiūtės-Gružauskienės")]
    [InlineData("Edgaras Puchovič", "Puchovič")]
    public void A_name_is_known_by_its_initial_and_its_genitive(string name, string genitive)
    {
        ProposalVoteRules.IsNamed(new NamedAuthor('E', genitive), name).ShouldBeTrue();
        ProposalVoteRules.IsNamed(new NamedAuthor('J', genitive), name).ShouldBeFalse();
        ProposalVoteRules.IsNamed(new NamedAuthor('E', "Petraičio"), name).ShouldBeFalse();
    }
}
