using Lt2.Notifications.Follows;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>Design 8.33.8: what became of a proposal, what of it a supporter is told, and until when.</summary>
public sealed class ProposalNewsRulesTests
{
    private const string Bill = "XVP-0412";

    private static readonly DateOnly Considered = new(2026, 11, 17);
    private static readonly DateTimeOffset At = VilniusTime.StartOf(Considered).AddHours(12);

    private static readonly ProposalFacts Open = new(
        Guid.Parse("00000000-0000-4000-8000-000000000412"), Bill, new DateOnly(2026, 11, 2), false, true, "Mažesnis tarifas parduodant šeimos verslą", "Kas keistųsi.", "ai", At.AddDays(-10));

    private static readonly ProposalOpinionFact Refuse = new([new ProposalOpinionPart("rejected", null)], "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/bandymas")
    {
        On = Considered.AddDays(-3), KnownAt = At.AddDays(-1),
    };

    private static readonly StageVoteFacts Final = new(5, Bill, "adoption", At.AddDays(7), false, true, 74, 44, 10, null);
    private static readonly RecordClosureFacts Rejected = new(Bill, "rejected", Considered, "https://e-seimas.lrs.lt/bandymas", At.AddHours(3));

    private static ProposalDecisionFact Decision(string outcome, string? part = null, bool atAdoption = false) => new(outcome, part, Considered, 1, atAdoption, At);

    private static string[] Kinds(IEnumerable<ProposalNews> news) => news.Select(n => n.Line.Kind).ToArray();

    [Fact]
    public void Nothing_is_told_of_a_proposal_that_nothing_happened_to_or_that_has_no_description()
    {
        ProposalNewsRules.Of(Open, null, null).ShouldBeEmpty();
        ProposalNewsRules.Of(Open with { Title = null, Opinion = Refuse }, Final, null).ShouldBeEmpty();
    }

    [Fact]
    public void The_committees_opinion_is_told_until_the_Seimas_votes_on_the_whole_proposal_or_it_is_considered_no_more()
    {
        var with = Open with { Opinion = Refuse };
        Kinds(ProposalNewsRules.Of(with, null, null)).ShouldBe(["opinion"]);
        Kinds(ProposalNewsRules.Of(with with { Decisions = [Decision("rejected", "3 straipsnis")] }, null, null)).ShouldBe(["opinion", "decided"]);
        Kinds(ProposalNewsRules.Of(with with { Decisions = [Decision("rejected")] }, null, null)).ShouldBe(["decided"]);
        Kinds(ProposalNewsRules.Of(with with { Open = false }, null, null)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true, false, "rejected", true)]
    [InlineData(true, true, "rejected", false)]
    [InlineData(false, false, "rejected", false)]
    [InlineData(true, false, "partly", false)]
    [InlineData(false, false, "accepted", false)]
    public void Only_one_refused_at_svarstymas_and_still_considered_can_be_put_again(bool open, bool atAdoption, string outcome, bool mayReturn)
    {
        var line = ProposalNewsRules.Of(Open with { Open = open, Decisions = [Decision(outcome, atAdoption: atAdoption)] }, null, null).ShouldHaveSingleItem().Line;
        (line.Kind, line.On, line.Outcome, line.AtAdoption, line.MayReturn).ShouldBe(("decided", Considered, outcome, atAdoption, mayReturn));
    }

    [Fact]
    public void A_withdrawn_proposal_tells_only_that_and_one_withdrawn_before_the_day_was_kept_tells_nothing()
    {
        var withdrawn = Open with { Withdrawn = true, Open = false, Opinion = Refuse };
        Kinds(ProposalNewsRules.Of(withdrawn with { WithdrawnAt = At }, Final, Rejected)).ShouldBe(["withdrawn"]);
        ProposalNewsRules.Of(withdrawn, Final, Rejected).ShouldBeEmpty();
    }

    [Fact]
    public void How_the_bill_ended_is_told_unless_the_whole_proposal_was_refused_at_the_adoption()
    {
        var closed = Open with { Open = false };
        Kinds(ProposalNewsRules.Of(closed, Final, Rejected)).ShouldBe(["final-vote"], "the vote on the bill says how it ended");
        Kinds(ProposalNewsRules.Of(closed, null, Rejected)).ShouldBe(["bill-rejected"]);
        Kinds(ProposalNewsRules.Of(closed, null, Rejected with { Reason = "withdrawn" })).ShouldBe(["bill-withdrawn"]);
        Kinds(ProposalNewsRules.Of(closed, null, Rejected with { Reason = "adopted" })).ShouldBe(["final-vote"], "the Seimas voted, though the open data has no numbers");
        Kinds(ProposalNewsRules.Of(closed with { Decisions = [Decision("accepted")] }, Final, null)).ShouldBe(["decided", "final-vote"]);
        Kinds(ProposalNewsRules.Of(closed with { Decisions = [Decision("rejected", "3 straipsnis", true)] }, Final, null)).ShouldBe(["decided", "final-vote"]);
        Kinds(ProposalNewsRules.Of(closed with { Decisions = [Decision("rejected", null, true)] }, Final, null)).ShouldBe(["decided"]);
    }

    [Fact]
    public void The_last_email_says_what_was_known_of_the_proposal_before_and_when_nothing_was_that_the_votes_do_not_tell()
    {
        var closed = Open with { Open = false, Decisions = [Decision("rejected")] };
        var end = ProposalNewsRules.Of(closed, Final, null).Where(n => n.Line.Kind == "final-vote").ToList();
        var (lines, notKnown) = ProposalNewsRules.Told(closed, end);
        lines.Select(l => (l.Kind, l.MayReturn)).ShouldBe([("decided", false), ("final-vote", false)]);
        notKnown.ShouldBeFalse();

        var silent = Open with { Open = false, Opinion = Refuse };
        (lines, notKnown) = ProposalNewsRules.Told(silent, ProposalNewsRules.Of(silent, Final, null).ToList());
        lines.Select(l => l.Kind).ShouldBe(["opinion", "final-vote"]);
        notKnown.ShouldBeTrue();

        (_, notKnown) = ProposalNewsRules.Told(silent, ProposalNewsRules.Of(silent, null, Rejected).ToList());
        notKnown.ShouldBeFalse("a rejected bill took no proposal in");

        var open = Open with { Opinion = Refuse, Decisions = [Decision("partly", "3 straipsnis")] };
        (lines, _) = ProposalNewsRules.Told(open, ProposalNewsRules.Of(open, null, null).Where(n => n.Line.Kind == "decided").ToList());
        lines.Select(l => l.Kind).ShouldBe(["decided"], "while the bill goes on only what happened");
    }

    [Fact]
    public void The_same_thing_read_again_is_the_same_event_and_a_corrected_one_another_and_a_key_names_only_the_proposal()
    {
        var with = Open with { Opinion = Refuse, Decisions = [Decision("rejected", "3 straipsnis")] };
        var keys = ProposalNewsRules.Of(with, Final, null).Select(n => n.Key).ToList();
        keys.ShouldBeUnique();
        keys.ShouldAllBe(k => k.Length <= 40 && ProposalNewsRules.ProposalOf(k) == Open.Id);
        ProposalNewsRules.Of(with with { Title = "Pataisytas pavadinimas" }, Final, null).Select(n => n.Key).ShouldBe(keys);
        ProposalNewsRules.Of(with with { Decisions = [Decision("partly", "3 straipsnis")] }, Final, null).Select(n => n.Key).Except(keys).Count().ShouldBe(1);
    }

    [Fact]
    public void An_opinion_is_recorded_within_two_weeks_of_the_conclusion_and_sent_within_three_days_of_the_site_reading_it()
    {
        var opinion = ProposalNewsRules.Of(Open with { Opinion = Refuse }, null, null).Single();
        ProposalNewsRules.IsSendable(opinion, Refuse.KnownAt!.Value.AddDays(3)).ShouldBeTrue();
        ProposalNewsRules.IsSendable(opinion, Refuse.KnownAt.Value.AddDays(3).AddMinutes(1)).ShouldBeFalse();
        ProposalNewsRules.IsRecent(opinion, VilniusTime.StartOf(Refuse.On!.Value.AddDays(14)).AddHours(12)).ShouldBeTrue();
        ProposalNewsRules.IsRecent(opinion, VilniusTime.StartOf(Refuse.On.Value.AddDays(15)).AddHours(12)).ShouldBeFalse();

        var vote = ProposalNewsRules.Of(Open with { Decisions = [Decision("rejected")] }, null, null).Single();
        ProposalNewsRules.IsSendable(vote, At.AddDays(3)).ShouldBeTrue();
        ProposalNewsRules.IsSendable(vote, At.AddDays(3).AddMinutes(1)).ShouldBeFalse();
    }
}
