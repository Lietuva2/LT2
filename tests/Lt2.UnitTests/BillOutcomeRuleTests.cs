using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.UnitTests;

/// <summary>
/// Design 7.2, "How a bill ended": which end an e-seimas chronology names, which bills' pages are asked for and when, and which
/// vote a status makes the adoption.
/// </summary>
public sealed class BillOutcomeRuleTests
{
    private const string NoDecision = "Sprendimas nepriimtas – dėl šio įstatymo priėmimo";
    private const string Rejection = "Pritarta bendru sutarimu – pagrindinio komiteto pasiūlymui atmesti projektą Nr. XVP-0412";

    private static readonly DateTimeOffset Held = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 17);

    private static OutcomeVote Vote(string wording, int minutes = 0, long id = 1, VoteKind kind = VoteKind.Other, BillStage? stage = null) =>
        new(id, Held.AddMinutes(minutes), wording, kind, stage);

    private static OutcomeVote Adoption(int minutes = 0, long id = 1) =>
        Vote("Pritarta – dėl šio įstatymo priėmimo", minutes, id, VoteKind.StageResult, BillStage.Adoption);

    [Fact]
    public void The_end_is_the_chronologys_last_line_when_it_is_an_adoption_a_rejection_or_a_withdrawal()
    {
        var registered = new ChronologyEntry(new DateOnly(2026, 9, 4), "Projektas užregistruotas registre", "XVP-0412");
        BillOutcomeRules.Of([]).ShouldBeNull();
        BillOutcomeRules.Of([registered]).ShouldBeNull();
        BillOutcomeRules.Of([registered, new(Day, "Priimtas teisės aktas", "XV-1379")]).ShouldBe(new StatedOutcome("adopted", Day, "XV-1379"));
        BillOutcomeRules.Of([registered, new(Day, "Priimtas teisės aktas", "XVP-0412(2)")]).ShouldBe(new StatedOutcome("adopted", Day, null), "a bill's number is not an act's");
        BillOutcomeRules.Of([registered, new(Day, "Projektas atmestas", "XVP-0412(2)")]).ShouldBe(new StatedOutcome("rejected", Day, null));
        BillOutcomeRules.Of([registered, new(Day, "Projektas atsiimtas", "XVP-0412")]).ShouldBe(new StatedOutcome("withdrawn", Day, null));
        BillOutcomeRules.Of([new(Day, "Projektas atmestas", null), registered]).ShouldBeNull("the bill goes on after it");
        BillOutcomeRules.Of([registered, new(Day, "Sukurtas naujas projekto variantas", "XVP-0412")]).ShouldBeNull();
    }

    [Theory]
    [InlineData(Rejection, true)]
    [InlineData("Pritarta – už pasiūlymą jį atmesti", true)]
    [InlineData("Pritarta – už pasiūlymą laikyti šį įstatymą nepriimtu", true)]
    [InlineData(NoDecision, true)]
    [InlineData("Sprendimas nepriimtas – dėl šios rezoliucijos priėmimo be pataisų", true)]
    [InlineData("Nepritarta – dėl pagrindinio komiteto siūlymo atmesti šį projektą", false)]
    [InlineData("Pritarta – už pasiūlymą grąžinti šį projektą iniciatoriams tobulinti", false)]
    [InlineData("Sprendimas nepriimtas – dėl pritarimo po pateikimo", false)]
    [InlineData("Pritarta – dėl pritarimo po svarstymo", false)]
    [InlineData(null, false)]
    public void A_vote_may_have_ended_the_bill_when_a_motion_to_reject_was_approved_or_an_adoption_is_worded_as_no_decision(string? wording, bool expected) =>
        BillOutcomeRules.MayHaveEnded(wording).ShouldBe(expected);

    [Fact]
    public void After_a_vote_that_may_have_ended_the_bill_its_page_is_asked_for_every_six_hours_for_a_week_then_daily_and_once_however_old()
    {
        OutcomeVote[] votes = [Vote(Rejection)];
        bool Due(DateTimeOffset now, DateTimeOffset? checkedAt, int attempts = 0) => BillOutcomeRules.IsDue(votes, checkedAt, attempts, now);

        Due(Held.AddHours(1), null).ShouldBeTrue();
        Due(Held.AddHours(6), Held.AddHours(1)).ShouldBeFalse();
        Due(Held.AddHours(7), Held.AddHours(1)).ShouldBeTrue();
        Due(Held.AddDays(8), Held.AddDays(8).AddHours(-7)).ShouldBeFalse("daily after a week");
        Due(Held.AddDays(8), Held.AddDays(7)).ShouldBeTrue();
        Due(Held.AddDays(31), Held.AddDays(7)).ShouldBeFalse("not again after a month");
        Due(Held.AddDays(300), null).ShouldBeTrue("once however old");
        Due(Held.AddHours(1), null, attempts: 5).ShouldBeFalse("five failures in a row");
        BillOutcomeRules.IsDue([Vote("Pritarta – dėl pritarimo po svarstymo")], null, 0, Held.AddHours(1)).ShouldBeFalse();
        BillOutcomeRules.IsDue([], null, 0, Held).ShouldBeFalse();
    }

    [Fact]
    public void Every_other_open_bills_page_is_asked_for_once_then_weekly()
    {
        BillOutcomeRules.IsOpenDue(null, 0, Held).ShouldBeTrue();
        BillOutcomeRules.IsOpenDue(Held, 0, Held.AddDays(6)).ShouldBeFalse();
        BillOutcomeRules.IsOpenDue(Held, 0, Held.AddDays(7)).ShouldBeTrue();
        BillOutcomeRules.IsOpenDue(null, 5, Held).ShouldBeFalse("five failures in a row");
    }

    [Theory]
    [InlineData("Pritarta bendru sutarimu – pasiūlymui patvirtinti slapto balsavimo biuletenio pavyzdį", true)]
    [InlineData(Rejection, false)]
    [InlineData(null, false)]
    public void A_vote_on_the_ballot_paper_is_not_the_one_that_ended_the_bill(string? wording, bool expected) =>
        BillOutcomeRules.IsOnBallotPaper(wording).ShouldBe(expected);

    [Fact]
    public void A_bill_is_registered_on_the_day_of_its_first_text_not_of_a_revision()
    {
        const string registered = "Projektas užregistruotas registre";
        BillOutcomeRules.RegisteredOn([new(new DateOnly(2023, 5, 4), registered, "XVP-0412"), new(new DateOnly(2025, 4, 1), registered, "XVP-0412(2)"), new(Day, "Projektas atmestas", null)])
            .ShouldBe(new DateOnly(2023, 5, 4));
        BillOutcomeRules.RegisteredOn([new(Day, "Priimtas teisės aktas", "XV-1379")]).ShouldBeNull();
        BillOutcomeRules.RegisteredOn([]).ShouldBeNull();
    }

    [Fact]
    public void After_an_adoption_the_page_is_asked_for_only_when_the_open_data_has_not_told_within_a_week()
    {
        OutcomeVote[] votes = [Vote(NoDecision), Adoption(7, 2)];
        BillOutcomeRules.IsDue(votes, null, 0, Held.AddDays(1)).ShouldBeFalse();
        BillOutcomeRules.IsDue(votes, null, 0, Held.AddDays(8)).ShouldBeTrue();
        BillOutcomeRules.IsDue(votes, Held.AddDays(8), 0, Held.AddDays(8).AddHours(7)).ShouldBeFalse();
        BillOutcomeRules.IsDue(votes, null, 0, Held.AddDays(31)).ShouldBeFalse();
    }

    [Fact]
    public void The_adopting_vote_is_the_days_last_no_decision_on_adoption_when_no_vote_of_the_day_is_the_adoption()
    {
        BillOutcomeRules.AdoptingVote(Day, [Vote(NoDecision), Vote(NoDecision, 7, 2), Vote("Pritarta – dėl darbotvarkės", 9, 3)]).ShouldBe(2);
        BillOutcomeRules.AdoptingVote(Day, [Vote(NoDecision), Adoption(7, 2)]).ShouldBeNull("the adoption is known");
        BillOutcomeRules.AdoptingVote(Day.AddDays(1), [Vote(NoDecision)]).ShouldBeNull("another day's vote");
        BillOutcomeRules.AdoptingVote(Day, [Vote("Sprendimas nepriimtas – dėl pritarimo po svarstymo")]).ShouldBeNull();
        BillOutcomeRules.AdoptingVote(Day, []).ShouldBeNull();
    }

    [Fact]
    public void A_vote_the_status_marks_is_the_adoption_whatever_its_numbers_and_only_when_worded_as_no_decision()
    {
        var few = new VoteTotals(40, 0, 5, 45, 141);
        VoteRules.Classify(NoDecision, null, few).ShouldBe((VoteKind.Other, null));
        VoteRules.Classify(NoDecision, null, few, adoptedByStatus: true).ShouldBe((VoteKind.StageResult, BillStage.Adoption));
        VoteRules.Classify("Pritarta – dėl darbotvarkės", null, few, adoptedByStatus: true).ShouldBe((VoteKind.Procedural, null));
    }
}
