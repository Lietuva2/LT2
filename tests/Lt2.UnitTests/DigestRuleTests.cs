using Lt2.Notifications.Digests;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>Design 8.4: when summaries are made and what goes in them.</summary>
public sealed class DigestRuleTests
{
    private static readonly DateOnly Monday = new(2026, 11, 16);
    private static readonly TimeOnly Seven = new(7, 0);

    private static DigestCandidate Candidate(string bill, bool reached = true, bool held = false, PlannedDate? planned = null, int participants = 100) =>
        new(Guid.NewGuid(), bill, bill, participants, participants, 0, 0, 100, reached, held, null, null, planned);

    private static DateTimeOffset Vilnius(DateOnly day, int hour, int minute = 0) => DigestRules.At(day, new TimeOnly(hour, minute));

    [Fact]
    public void The_weekly_summary_goes_on_the_coming_monday_or_today_on_a_monday()
    {
        DigestRules.WeeklySendingDay(Monday).ShouldBe(Monday);
        DigestRules.WeeklySendingDay(Monday.AddDays(-1)).ShouldBe(Monday, "Sunday: tomorrow");
        DigestRules.WeeklySendingDay(Monday.AddDays(-6)).ShouldBe(Monday, "Tuesday: the next Monday");
        DigestRules.WeeklySendingDay(Monday.AddDays(1)).ShouldBe(Monday.AddDays(7));
    }

    [Fact]
    public void A_summary_is_prepared_the_review_hours_before_it_goes_so_mondays_on_sunday_at_the_same_time()
    {
        DigestRules.PreparedAt(Vilnius(Monday, 7), 24).ShouldBe(Vilnius(Monday.AddDays(-1), 7));
        var wednesday = Monday.AddDays(2);
        DigestRules.PreparedAt(Vilnius(wednesday, 12), 24).ShouldBe(Vilnius(wednesday.AddDays(-1), 12), "before a Thursday sitting: Tuesday noon");
        DigestRules.PreparedAt(Vilnius(Monday, 7), 6).ShouldBe(Vilnius(Monday, 1));
    }

    [Fact]
    public void Preparing_on_the_vilnius_clock_keeps_the_hour_across_the_night_the_clocks_change()
    {
        // 2026-10-25 is the last Sunday of October: the clocks go back that night; Monday 07:00 is still prepared at Sunday 07:00.
        var monday = new DateOnly(2026, 10, 26);
        var prepared = DigestRules.PreparedAt(DigestRules.At(monday, new TimeOnly(7, 0)), 24);
        TimeZoneInfo.ConvertTime(prepared, VilniusTime.Zone).DateTime.ShouldBe(new DateTime(2026, 10, 25, 7, 0, 0));
    }

    [Fact]
    public void A_summary_is_prepared_once_from_its_preparation_time_until_its_sending_day_ends()
    {
        var sendAt = Vilnius(Monday, 7);
        DigestRules.PreparationDue(Vilnius(Monday.AddDays(-1), 6, 59), sendAt, 24, alreadyMade: false).ShouldBeFalse("before Sunday 07:00");
        DigestRules.PreparationDue(Vilnius(Monday.AddDays(-1), 7), sendAt, 24, false).ShouldBeTrue("Sunday 07:00");
        DigestRules.PreparationDue(Vilnius(Monday, 9), sendAt, 24, false).ShouldBeTrue("found late: prepared and gone at once");
        DigestRules.PreparationDue(Vilnius(Monday.AddDays(1), 0, 5), sendAt, 24, false).ShouldBeFalse("its day is over");
        DigestRules.PreparationDue(Vilnius(Monday.AddDays(-1), 8), sendAt, 24, alreadyMade: true).ShouldBeFalse("once");
    }

    [Fact]
    public void A_summary_with_nothing_qualifying_at_its_preparation_time_is_dropped_not_prepared_later()
    {
        DigestRules.OnPreparation(0).ShouldBe(DigestPreparation.Drop);
        DigestRules.OnPreparation(1).ShouldBe(DigestPreparation.Prepare);
        DigestRules.OnPreparation(12).ShouldBe(DigestPreparation.Prepare);
    }

    [Fact]
    public void A_prepared_summary_goes_on_its_sending_day_only()
    {
        var sendAt = Vilnius(Monday, 7);
        DigestRules.SendingDayPassed(Vilnius(Monday, 7, 5), sendAt).ShouldBeFalse();
        DigestRules.SendingDayPassed(Vilnius(Monday, 23, 59), sendAt).ShouldBeFalse("late, but still its day: it goes");
        DigestRules.SendingDayPassed(Vilnius(Monday.AddDays(1), 0, 1), sendAt).ShouldBeTrue("the worker was down all day: it does not go");
        DigestRules.SendingDayPassed(Vilnius(Monday.AddDays(3), 9), sendAt).ShouldBeTrue();
        DigestRules.SendingDayPassed(Vilnius(Monday.AddDays(3), 9), null).ShouldBeFalse("no sending time, nothing to miss");

        // The day is Vilnius's: Monday 01:30 in Vilnius is still Sunday in UTC, and a summary due Sunday 23:30 has missed it.
        DigestRules.SendingDayPassed(Vilnius(Monday, 1, 30), Vilnius(Monday.AddDays(-1), 23, 30)).ShouldBeTrue();
    }

    [Fact]
    public void A_before_vote_summarys_bill_stays_only_while_it_is_planned_for_that_sitting_at_a_voted_stage()
    {
        var thursday = Monday.AddDays(3);
        PlannedDate Plan(DateOnly day, string? stage = "consideration") => new("XVP-0412", day, stage, null, false);
        DigestRules.StillOnSitting(Candidate("XVP-0412", planned: Plan(thursday)), thursday).ShouldBeTrue();
        DigestRules.StillOnSitting(Candidate("XVP-0412", planned: Plan(thursday.AddDays(1))), thursday).ShouldBeFalse("moved to another day");
        DigestRules.StillOnSitting(Candidate("XVP-0412", planned: Plan(thursday, stage: null)), thursday).ShouldBeFalse("no longer at a voted stage");
        DigestRules.StillOnSitting(Candidate("XVP-0412"), thursday).ShouldBeFalse("off the agenda");
    }

    /// <summary>Considered on Tuesday and adopted on Thursday: two sittings, two votes.</summary>
    private static DigestCandidate OnTwoDays(string bill = "XVP-0412", string? tuesdayStage = "consideration", int participants = 100)
    {
        var tuesday = new PlannedDate(bill, Monday.AddDays(1), tuesdayStage, null, false);
        return Candidate(bill, planned: tuesday, participants: participants) with
        {
            PlannedDays = [tuesday, new PlannedDate(bill, Monday.AddDays(3), "adoption", null, false)],
        };
    }

    [Fact]
    public void A_bill_planned_for_two_sittings_is_in_the_before_vote_summary_of_each_with_that_sittings_day_and_stage()
    {
        var (tuesday, thursday) = (Monday.AddDays(1), Monday.AddDays(3));
        var bill = OnTwoDays();
        var covered = new HashSet<Guid>();

        DigestRules.BeforeVoteItems([bill], tuesday, covered).Single().Planned!.Stage.ShouldBe("consideration");
        var adopted = DigestRules.BeforeVoteItems([bill], thursday, covered).Single().Planned!;
        (adopted.Date, adopted.Stage).ShouldBe((thursday, "adoption"));
        DigestRules.BeforeVoteItems([bill], Monday.AddDays(2), covered).ShouldBeEmpty("no sitting of it that day");
        DigestRules.BeforeVoteItems([OnTwoDays(tuesdayStage: null)], tuesday, covered).ShouldBeEmpty("not voted on that day");
        DigestRules.BeforeVoteItems([OnTwoDays(tuesdayStage: null)], thursday, covered).Count.ShouldBe(1, "voted on that day, whatever the earlier one is");

        DigestRules.DayOf(DigestRules.BeforeVote, thursday, bill)!.Date.ShouldBe(thursday);
        DigestRules.DayOf(DigestRules.Weekly, null, bill)!.Date.ShouldBe(tuesday, "Monday's summary gives the first of the bill's days");
        DigestRules.Leaves(DigestRules.BeforeVote, thursday, bill, null, null, null, hasRecipient: true).ShouldBeNull("still planned for that sitting");
        DigestRules.Leaves(DigestRules.BeforeVote, thursday, Candidate("XVP-0412", planned: bill.Planned), null, null, null, hasRecipient: true)
            .ShouldBe(DigestLeaving.Moved, "Thursday's adoption was taken off the agenda");
    }

    [Fact]
    public void A_prepared_summary_goes_at_its_time_and_not_before()
    {
        var sendAt = Vilnius(Monday, 7);
        DigestRules.SendingDue(sendAt.AddSeconds(-1), sendAt).ShouldBeFalse();
        DigestRules.SendingDue(sendAt, sendAt).ShouldBeTrue("nobody approves it");
        DigestRules.SendingDue(sendAt, null).ShouldBeTrue("an urgent one goes at once");
    }

    [Fact]
    public void The_working_day_before_a_monday_sitting_is_the_friday() =>
        DigestRules.WorkingDayBefore(Monday).ShouldBe(Monday.AddDays(-3));

    [Fact]
    public void Only_records_that_reached_their_threshold_and_are_not_held_enter_summaries()
    {
        DigestRules.Eligible(Candidate("A")).ShouldBeTrue();
        DigestRules.Eligible(Candidate("B", reached: false)).ShouldBeFalse();
        DigestRules.Eligible(Candidate("C", held: true)).ShouldBeFalse();
    }

    [Fact]
    public void The_weekly_summary_lists_records_on_the_weeks_agenda_or_changed_notably_since_their_last_summary()
    {
        var onAgenda = Candidate("ON", planned: new PlannedDate("ON", Monday.AddDays(3), "adoption", null, false));
        var unchanged = Candidate("SAME", participants: 105);
        var grown = Candidate("GROWN", participants: 111);
        var fresh = Candidate("NEW");
        var last = new Dictionary<Guid, int> { [onAgenda.RecordId] = 100, [unchanged.RecordId] = 100, [grown.RecordId] = 100 };

        DigestRules.WeeklyItems([onAgenda, unchanged, grown, fresh], Monday, last, 0.10m).Select(c => c.BillNumber).ShouldBe(["ON", "GROWN", "NEW"]);
    }

    [Fact]
    public void A_weekly_summary_also_holds_eligible_bills_with_a_main_committee_day_that_week_for_that_committee_only()
    {
        var onAgenda = Candidate("ON", planned: new PlannedDate("ON", Monday.AddDays(3), "adoption", null, false));
        var committee = Candidate("COMMITTEE", participants: 100);
        var both = Candidate("BOTH", participants: 120);
        var below = Candidate("BELOW", reached: false);
        var last = new Dictionary<Guid, int> { [onAgenda.RecordId] = 100, [committee.RecordId] = 100, [both.RecordId] = 100 };
        var inCommittee = new HashSet<string> { "COMMITTEE", "BOTH", "BELOW" };

        DigestRules.WeeklyItems([onAgenda, committee, both, below], Monday, last, 0.10m, inCommittee).Select(c => c.BillNumber)
            .ShouldBe(["ON", "BOTH", "COMMITTEE"], "a bill below its threshold stays out whatever its committee");
        DigestRules.ForEveryone(committee, Monday, last, 0.10m).ShouldBeFalse("there only for its committee day");
        DigestRules.ForEveryone(both, Monday, last, 0.10m).ShouldBeTrue("changed notably: every recipient gets it");
        DigestRules.ForEveryone(onAgenda, Monday, last, 0.10m).ShouldBeTrue("planned in the plenary that week");
    }

    [Fact]
    public void A_record_changed_notably_when_its_participants_changed_by_at_least_the_set_share_since_its_last_summary()
    {
        DigestRules.ChangedNotably(110, 100, 0.10m).ShouldBeTrue("exactly the share");
        DigestRules.ChangedNotably(109, 100, 0.10m).ShouldBeFalse();
        DigestRules.ChangedNotably(90, 100, 0.10m).ShouldBeTrue("a fall counts as much as a rise");
        DigestRules.ChangedNotably(120, 100, 0.25m).ShouldBeFalse("the share is the setting's");
        DigestRules.ChangedNotably(125, 100, 0.25m).ShouldBeTrue();
    }

    [Fact]
    public void A_record_never_in_a_summary_counts_as_changed_notably_whatever_the_share() =>
        DigestRules.ChangedNotably(100, null, 1m).ShouldBeTrue();

    [Fact]
    public void A_higher_notable_change_share_leaves_a_grown_record_out_of_the_weekly_summary_unless_it_is_on_the_agenda()
    {
        var onAgenda = Candidate("ON", planned: new PlannedDate("ON", Monday.AddDays(3), "adoption", null, false));
        var grown = Candidate("GROWN", participants: 115);
        var last = new Dictionary<Guid, int> { [onAgenda.RecordId] = 100, [grown.RecordId] = 100 };

        DigestRules.WeeklyItems([onAgenda, grown], Monday, last, 0.10m).Select(c => c.BillNumber).ShouldBe(["ON", "GROWN"]);
        DigestRules.WeeklyItems([onAgenda, grown], Monday, last, 0.20m).Select(c => c.BillNumber).ShouldBe(["ON"]);
    }

    [Fact]
    public void A_before_vote_summary_holds_only_bills_voted_at_that_sitting_not_already_in_mondays_summary()
    {
        var thursday = Monday.AddDays(3);
        var covered = Candidate("COVERED", planned: new PlannedDate("COVERED", thursday, "adoption", null, false));
        var due = Candidate("DUE", planned: new PlannedDate("DUE", thursday, "consideration", null, false));
        var noStage = Candidate("NOSTAGE", planned: new PlannedDate("NOSTAGE", thursday, null, null, false));
        var later = Candidate("LATER", planned: new PlannedDate("LATER", thursday.AddDays(5), "adoption", null, false));

        DigestRules.BeforeVoteItems([covered, due, noStage, later], thursday, new HashSet<Guid> { covered.RecordId })
            .Select(c => c.BillNumber).ShouldBe(["DUE"]);
    }

    [Fact]
    public void A_summary_before_a_committees_sitting_holds_its_bills_over_the_threshold_or_brought_by_a_proposal_not_already_in_mondays()
    {
        var due = Candidate("DUE");
        var brought = Candidate("BROUGHT", reached: false, participants: 12);
        var below = Candidate("BELOW", reached: false, participants: 12);
        var held = Candidate("HELD", held: true);
        var covered = Candidate("COVERED");
        var elsewhere = Candidate("ELSEWHERE");

        DigestRules.BeforeCommitteeItems(
                [due, brought, below, held, covered, elsewhere],
                new HashSet<string> { "DUE", "BROUGHT", "BELOW", "HELD", "COVERED" },
                new HashSet<string> { "BROUGHT", "HELD", "ELSEWHERE" },
                new HashSet<Guid> { covered.RecordId })
            .Select(c => c.BillNumber).ShouldBe(["DUE", "BROUGHT"]);
    }

    private static DigestProposals Supported(int supporters) =>
        new([new DigestProposal(Guid.NewGuid(), "Vėlesnė įsigaliojimo data", true, [], "Pavyzdinė asociacija", supporters, null)], 1);

    /// <summary>Design 8.33.5: each refused part with its own day, and only what was refused at Svarstymas and can still come back.</summary>
    [Fact]
    public void A_summary_says_of_each_day_what_the_Seimas_refused_at_the_consideration_and_not_what_it_refused_at_the_adoption()
    {
        var (first, second) = (new DateOnly(2026, 11, 18), new DateOnly(2026, 11, 20));
        ProposalDecisionFact Said(string outcome, string? part, DateOnly on, bool atAdoption = false) => new(outcome, part, on, 1, atAdoption);

        DigestProposalRules.Refused(
            [Said("rejected", "5 straipsnis", second), Said("rejected", "preambulė", first), Said("rejected", "3 straipsnis", second), Said("accepted", "4 straipsnis", second),
             Said("rejected", "6 straipsnis", second.AddDays(7), atAdoption: true)])
            .ShouldBe([new DigestRefusal(first, "preambulė"), new DigestRefusal(second, "5 straipsnis, 3 straipsnis")]);
        DigestProposalRules.Refused([Said("rejected", null, second)]).ShouldBe([new DigestRefusal(second, null)]);
        DigestProposalRules.Refused([Said("rejected", "3 straipsnis", second, atAdoption: true)]).ShouldBeNull();
        DigestProposalRules.Refused([]).ShouldBeNull();
    }

    [Fact]
    public void A_proposal_brings_its_bill_from_the_settings_number_of_supporters()
    {
        DigestRules.BroughtByProposal(Supported(50), 50).ShouldBeTrue();
        DigestRules.BroughtByProposal(Supported(49), 50).ShouldBeFalse();
        DigestRules.BroughtByProposal(null, 1).ShouldBeFalse("no proposal with enough supporters to be named");
    }

    [Fact]
    public void A_bill_leaves_the_summary_before_a_committees_sitting_when_the_committee_no_longer_has_it_that_day_or_nothing_brings_it()
    {
        var day = Monday.AddDays(2);
        var plan = new DigestCommitteePlan("biudzeto", "Biudžeto ir finansų komitetas", day, null);

        string? Leaves(bool reached, DigestProposals? proposals, DigestCommitteePlan? now, bool hasRecipient = true) =>
            DigestRules.Leaves(DigestRules.BeforeCommittee, day, Candidate("XVP-0412", reached: reached), "biudzeto", now, proposals, hasRecipient);

        Leaves(true, null, plan).ShouldBeNull();
        Leaves(false, Supported(48), plan).ShouldBeNull("still named, whatever left since");
        Leaves(false, null, plan).ShouldBe("support", "its proposal is no longer considered");
        Leaves(true, null, null).ShouldBe("moved", "off the agenda");
        Leaves(true, null, plan with { Committee = "teises" }).ShouldBe("moved", "another committee's now");
        Leaves(true, null, plan, hasRecipient: false).ShouldBe("recipients", "every member had it on Monday or has no address");
        Leaves(false, null, plan, hasRecipient: false).ShouldBe("support", "the bill's own reason first");
    }

    [Fact]
    public void A_bill_closed_or_held_leaves_any_prepared_summary_and_one_off_its_sitting_only_the_before_vote_one()
    {
        var sitting = Monday.AddDays(3);
        var bill = Candidate("XVP-0412");
        foreach (var kind in new[] { "weekly", "before-vote", "before-committee", "urgent" })
        {
            DigestRules.Leaves(kind, sitting, null, null, null, null, hasRecipient: true).ShouldBe("closed");
            DigestRules.Leaves(kind, sitting, bill with { Held = true }, null, null, null, hasRecipient: true).ShouldBe("held");
        }

        DigestRules.Leaves("before-vote", sitting, bill, null, null, null, hasRecipient: true).ShouldBe("moved");
        DigestRules.Leaves("weekly", null, bill, null, null, null, hasRecipient: true).ShouldBeNull();
    }

    [Fact]
    public void An_mp_gets_at_most_the_weekly_ceiling_and_an_urgent_summary_may_exceed_it_by_one()
    {
        DigestRules.WithinCeiling(alreadyThisWeek: 1, maxPerWeek: 2, urgent: false).ShouldBeTrue();
        DigestRules.WithinCeiling(2, 2, urgent: false).ShouldBeFalse();
        DigestRules.WithinCeiling(2, 2, urgent: true).ShouldBeTrue();
        DigestRules.WithinCeiling(3, 2, urgent: true).ShouldBeFalse();
    }

    [Fact]
    public void Bills_on_the_agenda_come_first_by_date_then_the_rest_by_participation()
    {
        var soon = Candidate("SOON", planned: new PlannedDate("SOON", Monday.AddDays(1), "adoption", null, false), participants: 10);
        var later = Candidate("LATER", planned: new PlannedDate("LATER", Monday.AddDays(3), "adoption", null, false), participants: 900);
        var big = Candidate("BIG", participants: 5000);
        var small = Candidate("SMALL", participants: 50);
        DigestRules.Order([small, later, big, soon]).Select(c => c.BillNumber).ShouldBe(["SOON", "LATER", "BIG", "SMALL"]);
    }

    // Design 8.12.2 (owner, 2026-11-18): the day of the next summary that would hold a bill, said on its page once the
    // threshold is reached. Monday is 2026-11-16; sittings are on Tuesdays and Thursdays.

    private static readonly TimeOnly Noon = new(12, 0);

    private static NextSummaryFacts Facts(
        DateTimeOffset now, DateOnly[] sittings, DateOnly[]? weeklyMade = null, DateOnly[]? beforeVoteMade = null,
        DateOnly[]? covered = null, DateOnly[]? committee = null, int? last = null, bool weekly = true, bool beforeVote = true) =>
        new(now, weekly ? Seven : null, beforeVote ? Noon : null, sittings.ToHashSet(), (weeklyMade ?? []).ToHashSet(),
            (beforeVoteMade ?? []).ToHashSet(), (covered ?? []).ToHashSet(), (committee ?? []).ToHashSet(), last, 0.10m);

    private static PlannedDate Planned(DateOnly day, string? stage = "adoption") => new("XVP-0412", day, stage, null, false);

    [Fact]
    public void The_next_summary_of_a_bill_never_in_one_is_the_coming_weekly_summary_of_a_week_with_a_sitting()
    {
        var wednesday = Vilnius(Monday.AddDays(2), 10);
        DigestRules.NextSendingDay(Candidate("XVP-0412"), Facts(wednesday, [Monday.AddDays(8), Monday.AddDays(10)]))
            .ShouldBe(Monday.AddDays(7));
        DigestRules.NextSendingDay(Candidate("XVP-0412"), Facts(wednesday, [Monday.AddDays(15)]))
            .ShouldBe(Monday.AddDays(14), "a week without a sitting has no weekly summary");
        DigestRules.NextSendingDay(Candidate("XVP-0412"), Facts(wednesday, []))
            .ShouldBeNull("no sitting is known yet, so no day either");
    }

    [Fact]
    public void A_weekly_summary_already_prepared_is_not_the_next_one_for_a_bill_it_does_not_hold()
    {
        var sundayAfterPreparing = Vilnius(Monday.AddDays(6), 8);
        DigestRules.NextSendingDay(Candidate("XVP-0412"),
                Facts(sundayAfterPreparing, [Monday.AddDays(8), Monday.AddDays(15)], weeklyMade: [Monday.AddDays(7)]))
            .ShouldBe(Monday.AddDays(14));
    }

    [Fact]
    public void A_bill_that_barely_changed_since_its_last_summary_waits_for_the_week_it_is_planned_in()
    {
        var wednesday = Vilnius(Monday.AddDays(2), 10);
        var bill = Candidate("XVP-0412", planned: Planned(Monday.AddDays(17)), participants: 105);
        DigestRules.NextSendingDay(bill, Facts(wednesday, [Monday.AddDays(8), Monday.AddDays(17)], last: 100))
            .ShouldBe(Monday.AddDays(14), "the Monday of its sitting's week holds it");
        DigestRules.NextSendingDay(Candidate("XVP-0412", participants: 105), Facts(wednesday, [Monday.AddDays(8)], last: 100))
            .ShouldBeNull("not planned and not changed notably: no summary holds it");
        DigestRules.NextSendingDay(Candidate("XVP-0412", participants: 111), Facts(wednesday, [Monday.AddDays(8)], last: 100))
            .ShouldBe(Monday.AddDays(7), "changed by 10 % or more: the coming weekly summary");
    }

    /// <summary>Design 8.32.5: the weekly summary holds a bill its main committee considers that week, so its page names that day.</summary>
    [Fact]
    public void A_bill_that_barely_changed_is_in_the_weekly_summary_of_the_week_its_committee_considers_it()
    {
        var wednesday = Vilnius(Monday.AddDays(2), 10);
        var bill = Candidate("XVP-0412", participants: 105);
        DateOnly[] sittings = [Monday.AddDays(8), Monday.AddDays(15)];
        DigestRules.NextSendingDay(bill, Facts(wednesday, sittings, committee: [Monday.AddDays(14)], last: 100)).ShouldBe(Monday.AddDays(14));
        DigestRules.NextSendingDay(bill, Facts(wednesday, [Monday.AddDays(8)], committee: [Monday.AddDays(14)], last: 100))
            .ShouldBeNull("no sitting is known that week, so no weekly summary yet");
        DigestRules.NextSendingDay(bill, Facts(wednesday, sittings, weeklyMade: [Monday.AddDays(14)], committee: [Monday.AddDays(14)], last: 100)).ShouldBeNull();
    }

    [Fact]
    public void The_before_vote_summary_comes_first_when_this_weeks_monday_summary_went_without_the_bill()
    {
        var tuesday = Vilnius(Monday.AddDays(1), 10);
        var thursday = Monday.AddDays(3);
        var bill = Candidate("XVP-0412", planned: Planned(thursday), participants: 105);
        DigestRules.NextSendingDay(bill, Facts(tuesday, [thursday, Monday.AddDays(8)], weeklyMade: [Monday], last: 100))
            .ShouldBe(Monday.AddDays(2), "12:00 on the working day before the sitting");
        DigestRules.NextSendingDay(bill, Facts(tuesday, [thursday, Monday.AddDays(8)], weeklyMade: [Monday], covered: [thursday], last: 100))
            .ShouldBeNull("Monday's summary already held it for that sitting");
        DigestRules.NextSendingDay(bill, Facts(tuesday, [thursday], weeklyMade: [Monday], beforeVoteMade: [thursday], last: 100))
            .ShouldBeNull("that sitting's before-vote summary is made already");
        DigestRules.NextSendingDay(Candidate("XVP-0412", planned: Planned(thursday, stage: null), participants: 105),
                Facts(tuesday, [thursday], weeklyMade: [Monday], last: 100))
            .ShouldBeNull("a stage that is not voted on has no before-vote summary");
    }

    [Fact]
    public void A_bill_on_two_sittings_has_a_next_summary_before_the_second_when_the_first_is_covered_or_past_due()
    {
        var (tuesday, thursday) = (Monday.AddDays(1), Monday.AddDays(3));
        var monday = Vilnius(Monday, 10);
        DigestRules.NextSendingDay(OnTwoDays(participants: 105), Facts(monday, [tuesday, thursday], weeklyMade: [Monday], covered: [tuesday], last: 100))
            .ShouldBe(Monday.AddDays(2), "Monday's summary held it for Tuesday, not for Thursday");
        DigestRules.NextSendingDay(OnTwoDays(participants: 105), Facts(monday, [tuesday, thursday], weeklyMade: [Monday], last: 100))
            .ShouldBe(Monday, "in no summary yet: the one before Tuesday comes first");
        DigestRules.NextSendingDay(OnTwoDays(participants: 105),
                Facts(monday, [tuesday, thursday], weeklyMade: [Monday], beforeVoteMade: [thursday], covered: [tuesday], last: 100))
            .ShouldBeNull("both sittings have their summary");
    }

    [Fact]
    public void A_bill_under_its_threshold_or_held_has_no_next_summary_and_a_time_switched_off_none_of_its_kind()
    {
        var wednesday = Vilnius(Monday.AddDays(2), 10);
        DigestRules.NextSendingDay(Candidate("XVP-0412", reached: false), Facts(wednesday, [Monday.AddDays(8)])).ShouldBeNull();
        DigestRules.NextSendingDay(Candidate("XVP-0412", held: true), Facts(wednesday, [Monday.AddDays(8)])).ShouldBeNull();
        DigestRules.NextSendingDay(Candidate("XVP-0412"), Facts(wednesday, [Monday.AddDays(8)], weekly: false)).ShouldBeNull();
        DigestRules.NextSendingDay(Candidate("XVP-0412", planned: Planned(Monday.AddDays(8))), Facts(wednesday, [Monday.AddDays(8)], weekly: false))
            .ShouldBe(Monday.AddDays(7), "with no weekly summary, the before-vote one: the working day before Tuesday's sitting");
    }
}