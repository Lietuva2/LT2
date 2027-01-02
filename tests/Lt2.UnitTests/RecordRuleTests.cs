using Lt2.Appeals.Domain;
using Lt2.Appeals;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>Design 8.12.1, 8.12.3: every active bill is open; one record per bill; moderation after the fact.</summary>
public sealed class RecordRuleTests
{
    [Fact]
    public void A_member_takes_part_on_an_active_bill_without_a_record_and_on_an_open_record()
    {
        RecordRules.CheckParticipation(null, billFinished: false).ShouldBeNull();
        RecordRules.CheckParticipation(BillRecordStatuses.Open, billFinished: false).ShouldBeNull();
    }

    [Theory]
    [InlineData(BillRecordStatuses.Closed)]
    [InlineData(BillRecordStatuses.Rejected)]
    public void A_closed_or_hidden_record_takes_no_sides_or_arguments(string status) =>
        RecordRules.CheckParticipation(status, billFinished: false).ShouldBe("record.not-open");

    [Fact]
    public void A_finished_bill_nobody_took_part_in_gets_no_record() =>
        RecordRules.CheckParticipation(null, billFinished: true).ShouldBe("record.not-open");

    [Fact]
    public void Taking_part_ends_when_the_final_vote_is_recorded_before_the_record_is_closed()
    {
        RecordRules.CheckParticipation(BillRecordStatuses.Open, billFinished: true).ShouldBe("record.not-open");
        RecordRules.IsFinished(BillRecordStatuses.Open, finalVoteRecorded: true).ShouldBeTrue();
        RecordRules.IsFinished(BillRecordStatuses.Closed, finalVoteRecorded: false).ShouldBeTrue();
        RecordRules.IsFinished(null, finalVoteRecorded: false).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, true, "statement.required")]
    [InlineData("  ", true, "statement.required")]
    [InlineData(null, false, null)]
    [InlineData("Paaiškinimas.", true, null)]
    public void A_moderators_statement_is_checked_where_it_is_stored(string? statement, bool required, string? error) =>
        StatementRules.Check(statement, required).ShouldBe(error);

    [Fact]
    public void A_moderators_statement_is_at_most_1000_characters()
    {
        StatementRules.Check(new string('a', 1000), required: true).ShouldBeNull();
        StatementRules.Check(new string('a', 1001), required: false).ShouldBe("staff-statement.too-long");
    }

    [Theory]
    [InlineData(BillRecordStatuses.Open, true)]
    [InlineData(BillRecordStatuses.Closed, true)]
    [InlineData(BillRecordStatuses.Rejected, false)]
    public void Open_and_closed_records_are_shown_and_a_hidden_one_is_not(string status, bool shown) =>
        RecordRules.IsShown(status).ShouldBe(shown);

    [Fact]
    public void A_hidden_record_comes_back_as_it_was()
    {
        RecordRules.RestoredStatus(closedAt: null).ShouldBe(BillRecordStatuses.Open);
        RecordRules.RestoredStatus(closedAt: DateTimeOffset.UnixEpoch).ShouldBe(BillRecordStatuses.Closed);
        RecordRules.CheckRestore(BillRecordStatuses.Rejected).ShouldBeNull();
        RecordRules.CheckRestore(BillRecordStatuses.Open).ShouldBe("moderation.wrong-state");
    }

    [Fact]
    public void A_moderator_writes_a_description_on_an_open_record_with_a_statement_and_a_changed_text()
    {
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Open, "", "Projektas keičia rinkliavas.", "Projektas darbotvarkėje.").ShouldBeNull();
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Open, "", "Projektas keičia rinkliavas.", " ").ShouldBe("statement.required");
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Rejected, "", "Projektas keičia rinkliavas.", "Taisau.").ShouldBe("moderation.wrong-state");
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Open, "Tas pats.", "Tas pats.", "Taisau.").ShouldBe("description.unchanged");
    }

    [Fact]
    public void A_description_is_unchanged_only_when_the_text_the_address_and_the_plain_title_all_are()
    {
        const string Text = "Tas pats.";
        const string Url = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/bandymas";
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Open, Text, Text, "Taisau.", Url, Url, "Pavadinimas", "Pavadinimas").ShouldBe("description.unchanged");
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Open, Text, Text, "Taisau.", Url, Url, "Pavadinimas", "  Pavadinimas ").ShouldBe("description.unchanged", "the title is compared normalised");
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Open, Text, Text, "Taisau.", Url, Url, null, " ").ShouldBe("description.unchanged", "a blank title is none");
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Open, Text, Text, "Taisau.", Url, Url, "Pavadinimas", "Kitas pavadinimas").ShouldBeNull();
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Open, Text, Text, "Taisau.", Url, Url, null, "Pavadinimas").ShouldBeNull("a title added to an untitled text");
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Open, Text, Text, "Taisau.", Url, Url, "Pavadinimas", null).ShouldBeNull("a title removed");
    }

    [Fact]
    public void After_the_final_vote_a_moderator_still_corrects_removes_or_confirms_the_description()
    {
        RecordRules.CheckDescriptionWrite(BillRecordStatuses.Closed, "Senas.", "Pataisytas.", "Taisau klaidą.").ShouldBeNull();
        RecordRules.CheckRemove(BillRecordStatuses.Closed, "Senas.", "Klaidingas.").ShouldBeNull();
        RecordRules.CheckRemove(BillRecordStatuses.Rejected, "Senas.", "Klaidingas.").ShouldBe("moderation.wrong-state");
        RecordRules.CheckConfirm(BillRecordStatuses.Closed, DescriptionSources.Ai).ShouldBeNull();
    }

    [Theory]
    [InlineData("keep", null)]
    [InlineData("describe", null)]
    [InlineData("undescribe", null)]
    [InlineData("threshold", "moderation.wrong-state")]
    [InlineData("hold", "moderation.wrong-state")]
    [InlineData("release", "moderation.wrong-state")]
    [InlineData("urgent", "moderation.wrong-state")]
    [InlineData("confirm", "moderation.wrong-state")]
    public void On_a_closed_record_only_palikti_and_the_description_remain_of_the_record_actions(string action, string? error)
    {
        RecordRules.CheckRecordAction(BillRecordStatuses.Closed, action).ShouldBe(error);
        RecordRules.CheckRecordAction(BillRecordStatuses.Open, action).ShouldBeNull();
        RecordRules.CheckRecordAction(BillRecordStatuses.Rejected, action).ShouldBe("moderation.wrong-state");
    }

    [Theory]
    [InlineData("hide", ReasonStatuses.Published, null)]
    [InlineData("hide", ReasonStatuses.Pending, null)]
    [InlineData("restore", ReasonStatuses.Hidden, null)]
    [InlineData("publish", ReasonStatuses.Published, null)]
    [InlineData("publish", ReasonStatuses.Pending, "moderation.wrong-state")]
    [InlineData("merge", ReasonStatuses.Published, "moderation.wrong-state")]
    public void On_a_closed_record_an_argument_is_only_hidden_restored_or_kept(string action, string reasonStatus, string? error)
    {
        RecordRules.CheckReasonAction(BillRecordStatuses.Closed, action, reasonStatus).ShouldBe(error);
        RecordRules.CheckReasonAction(BillRecordStatuses.Open, action, reasonStatus).ShouldBeNull();
        RecordRules.CheckReasonAction(BillRecordStatuses.Rejected, action, reasonStatus).ShouldBe("moderation.wrong-state");
    }

    [Fact]
    public void A_description_started_from_a_draft_keeps_its_label_through_later_corrections()
    {
        RecordRules.SourceOfModeratorText(fromDraft: true, writtenByAi: false, currentSource: null).ShouldBe(DescriptionSources.AiDraft);
        RecordRules.SourceOfModeratorText(fromDraft: false, writtenByAi: false, currentSource: null).ShouldBe(DescriptionSources.Moderator);
        RecordRules.SourceOfModeratorText(fromDraft: false, writtenByAi: false, currentSource: DescriptionSources.AiDraft).ShouldBe(DescriptionSources.AiDraft);
    }

    /// <summary>
    /// Design 8.13 (owner, 2026-11-25): a description an AI agent wrote and sent through the moderator's form is "ai"
    /// ("Sukurta DI · žmonių neperžiūrėta"), whatever it started from and whatever it was before: nobody has read it.
    /// </summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, DescriptionSources.Moderator)]
    [InlineData(true, DescriptionSources.Moderator)]
    [InlineData(false, DescriptionSources.AiDraft)]
    [InlineData(true, DescriptionSources.AiDraft)]
    [InlineData(false, DescriptionSources.Ai)]
    public void A_description_written_by_an_AI_agent_is_ai_whatever_it_started_from_or_was(bool fromDraft, string? currentSource) =>
        RecordRules.SourceOfModeratorText(fromDraft, writtenByAi: true, currentSource).ShouldBe(DescriptionSources.Ai);

    [Theory]
    [InlineData(0, true, false, false)]
    [InlineData(1, true, false, true)]
    [InlineData(1, false, false, false)]
    [InlineData(1, true, true, false)]
    public void A_bill_under_its_threshold_on_the_agenda_needs_a_moderator_only_once_someone_takes_part(int participants, bool planned, bool reached, bool listed) =>
        RecordRules.UnderThresholdOnAgenda(participants, planned, reached).ShouldBe(listed);

    private static readonly DateOnly Planned = new(2026, 12, 3);

    [Theory]
    [InlineData(null, null, null, 3, true)]                       // never kept
    [InlineData("2026-12-03", "adoption", 3, 3, false)]           // kept for this date and stage
    [InlineData("2026-12-03", "adoption", 3, 49, false)]          // more participants, still under half of 100
    [InlineData("2026-12-03", "adoption", 3, 50, true)]           // reached half of its threshold after being kept below it
    [InlineData("2026-12-03", "adoption", 60, 70, false)]         // kept when already over half: stays out
    [InlineData("2026-12-01", "adoption", 3, 3, true)]            // the date changed
    [InlineData("2026-12-03", "consideration", 3, 3, true)]       // the stage changed
    public void A_bill_kept_on_the_agenda_comes_back_when_its_date_or_stage_changes_or_it_nears_its_threshold(
        string? keptFor, string? keptStage, int? keptParticipants, int participants, bool listed) =>
        RecordRules.UnderThresholdOnAgendaDue(
            participants, Planned, "adoption", reached: false, threshold: 100,
            keptFor is null ? null : DateOnly.Parse(keptFor, System.Globalization.CultureInfo.InvariantCulture), keptStage, keptParticipants).ShouldBe(listed);

    [Fact]
    public void A_bill_not_under_its_threshold_on_the_agenda_is_not_in_the_queue_for_it_kept_or_not()
    {
        RecordRules.UnderThresholdOnAgendaDue(0, Planned, "adoption", false, 100, null, null, null).ShouldBeFalse();
        RecordRules.UnderThresholdOnAgendaDue(3, null, null, false, 100, null, null, null).ShouldBeFalse();
        RecordRules.UnderThresholdOnAgendaDue(3, Planned, "adoption", true, 100, null, null, null).ShouldBeFalse();
    }

    [Theory]
    [InlineData(49, 100, false)]
    [InlineData(50, 100, true)]
    [InlineData(26, 51, true)]
    [InlineData(25, 51, false)]
    public void Near_its_threshold_is_at_least_half_of_it(int participants, int threshold, bool near) =>
        RecordRules.NearThreshold(participants, threshold).ShouldBe(near);
}

/// <summary>Design 8.12.5 (decided 2026-11-14): the orders of /projektai and the front page's cards, and the search.</summary>
public sealed class BillListRuleTests
{
    private sealed record Bill(string Number, int Participants, int Arguments, DateOnly? Planned, int Followers = 0);

    private static readonly DateOnly Soon = new(2026, 11, 17);
    private static readonly DateOnly Later = new(2026, 11, 24);

    private static string[] Order(string sort, params Bill[] bills) =>
        BillListRules.Order(bills, sort, b => b.Participants, b => b.Arguments, b => b.Followers, b => b.Planned, b => b.Number).Select(b => b.Number).ToArray();

    [Fact]
    public void Activity_is_participants_plus_published_arguments_plus_followers() =>
        BillListRules.Activity(participants: 10, arguments: 3, followers: 4).ShouldBe(17);

    [Fact]
    public void By_activity_followers_count_as_participants_and_arguments_and_a_bill_with_only_followers_has_activity()
    {
        Bill[] bills = [new("A", 2, 0, null), new("B", 0, 0, null, Followers: 3), new("C", 1, 1, Soon), new("D", 0, 0, Soon)];
        Order(BillSorts.Activity, bills).ShouldBe(["B", "C", "A", "D"], "3, then 2 by the soonest planned date, then 2 without one, then nothing");
    }

    [Fact]
    public void By_participants_and_by_arguments_followers_only_break_ties_through_activity()
    {
        Bill[] bills = [new("A", 2, 1, null), new("B", 2, 1, null, Followers: 1), new("C", 1, 0, null, Followers: 9)];
        Order(BillSorts.Participants, bills).ShouldBe(["B", "A", "C"]);
        Order(BillSorts.Arguments, bills).ShouldBe(["B", "A", "C"]);
    }

    [Fact]
    public void By_the_latest_activity_the_last_touched_comes_first_and_bills_without_any_last()
    {
        var at = new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);
        var last = new Dictionary<string, DateTimeOffset?> { ["A"] = at, ["B"] = at.AddMinutes(5), ["C"] = null, ["D"] = at.AddDays(-1) };
        Bill[] bills = [new("A", 50, 0, null), new("B", 1, 0, null), new("C", 99, 9, Soon), new("D", 3, 0, null)];
        BillListRules.Order(bills, BillSorts.Latest, b => b.Participants, b => b.Arguments, b => b.Followers, b => b.Planned, b => b.Number, b => last[b.Number])
            .Select(b => b.Number).ShouldBe(["B", "A", "D", "C"], "owner, 2026-11-17: the latest first, none last whatever its activity");
        BillSorts.Of("latest").ShouldBe(BillSorts.Latest);
    }

    [Fact]
    public void By_activity_the_most_active_comes_first_and_activity_is_the_default()
    {
        Bill[] bills = [new("A", 5, 0, null), new("B", 3, 4, null), new("C", 6, 0, null)];
        Order(BillSorts.Activity, bills).ShouldBe(["B", "C", "A"]);
        Order(BillSorts.Of(null), bills).ShouldBe(["B", "C", "A"]);
        Order(BillSorts.Of("nonsense"), bills).ShouldBe(["B", "C", "A"]);
    }

    [Fact]
    public void Finished_bills_come_by_the_day_the_seimas_decided_not_the_day_the_site_learned_of_it()
    {
        var learned = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        (string Number, DateOnly? Decided, DateTimeOffset? Closed)[] bills =
        [
            ("LEARNED-LATE", new DateOnly(2025, 6, 19), learned), ("X-2", Later, learned.AddDays(-9)), ("X-1", Later, learned.AddDays(-9)),
            ("X-3", Later, learned.AddDays(-8)), ("UNKNOWN", null, null), ("NEWEST", Later.AddDays(2), learned.AddDays(-9)),
        ];
        BillListRules.OrderClosed(bills, b => b.Decided, b => b.Closed, b => b.Number).Select(b => b.Number)
            .ShouldBe(["NEWEST", "X-3", "X-1", "X-2", "LEARNED-LATE", "UNKNOWN"], "within a day the latest closed first, then by number");
    }

    [Fact]
    public void Finished_bills_by_activity_put_the_most_active_first_and_equal_ones_by_the_latest_decision()
    {
        (string Number, DateOnly Decided, int Activity)[] bills = [("OLD", Soon, 0), ("BUSY", Soon, 9), ("NEW", Later, 0), ("SOME", Soon, 2), ("SOME-NEW", Later, 2)];
        BillListRules.OrderClosed(bills, b => b.Decided, _ => null, b => b.Number, b => b.Activity).Select(b => b.Number)
            .ShouldBe(["BUSY", "SOME-NEW", "SOME", "NEW", "OLD"]);
        BillSorts.OfClosed("activity").ShouldBe(BillSorts.Activity);
        foreach (var other in new[] { null, "decided", "planned", "nonsense" })
        {
            BillSorts.OfClosed(other).ShouldBe(BillSorts.Decided, "the latest decision is the default");
        }
    }

    [Fact]
    public void Bills_with_nothing_come_last_by_planned_date_then_number()
    {
        Order(BillSorts.Activity,
                new("X-3", 0, 0, null), new("X-2", 0, 0, Later), new("X-1", 0, 0, Soon), new("X-9", 1, 0, null), new("X-0", 0, 0, null))
            .ShouldBe(["X-9", "X-1", "X-2", "X-0", "X-3"]);
    }

    [Fact]
    public void Equal_activity_goes_by_planned_date_then_by_number()
    {
        Order(BillSorts.Activity, new("B", 2, 1, Later), new("C", 3, 0, Soon), new("A", 1, 2, Later))
            .ShouldBe(["C", "A", "B"]);
    }

    [Fact]
    public void By_participants_and_by_arguments_ties_go_by_activity()
    {
        Bill[] bills = [new("A", 5, 1, null), new("B", 5, 4, null), new("C", 1, 9, null)];
        Order(BillSorts.Participants, bills).ShouldBe(["B", "A", "C"]);
        Order(BillSorts.Arguments, bills).ShouldBe(["C", "B", "A"]);
    }

    [Fact]
    public void By_planned_date_the_soonest_first_and_bills_without_one_last()
    {
        Order(BillSorts.Planned, new("A", 9, 9, null), new("B", 0, 0, Later), new("C", 0, 0, Soon), new("D", 1, 0, Later))
            .ShouldBe(["C", "D", "B", "A"]);
    }

    /// <summary>
    /// Design 8.11.2, "Seimas baigė svarstyti": how the Seimas finished a bill for its followers, by the rule taking part closes
    /// on: a closed record's reason and day, else the final vote, else a decision still to apply, with its reason; nothing while it is not finished.
    /// </summary>
    [Fact]
    public void A_bill_ends_by_its_closed_record_its_final_vote_or_a_pending_decision_on_a_vilnius_day()
    {
        var lateEvening = new DateTimeOffset(2026, 12, 3, 22, 30, 0, TimeSpan.Zero); // 2026-12-04 00:30 in Vilnius
        var day = new DateOnly(2026, 12, 2);
        BillDecision Decided(string reason) => new(reason, null, lateEvening, "https://e-seimas.lrs.lt/bandymas");

        RecordRules.EndOf(BillRecordStatuses.Closed, ClosingReasons.Rejected, day, lateEvening, null, null).ShouldBe(new BillEnd("rejected", day));
        RecordRules.EndOf(BillRecordStatuses.Closed, ClosingReasons.Withdrawn, day, lateEvening, null, null).ShouldBe(new BillEnd("withdrawn", day));
        RecordRules.EndOf(BillRecordStatuses.Closed, ClosingReasons.Vote, null, lateEvening.AddHours(1), lateEvening, null)
            .ShouldBe(new BillEnd("vote", new DateOnly(2026, 12, 4)), "the vote's own day, not the close's");
        RecordRules.EndOf(BillRecordStatuses.Closed, ClosingReasons.Vote, null, lateEvening, null, null).ShouldBe(new BillEnd("vote", new DateOnly(2026, 12, 4)));
        RecordRules.EndOf(BillRecordStatuses.Open, null, null, null, lateEvening, null).ShouldBe(new BillEnd("vote", new DateOnly(2026, 12, 4)), "before the closing job");
        RecordRules.EndOf(null, null, null, null, lateEvening, null).ShouldBe(new BillEnd("vote", new DateOnly(2026, 12, 4)), "a bill nobody took part in");
        RecordRules.EndOf(BillRecordStatuses.Rejected, null, null, null, lateEvening, null).ShouldBe(new BillEnd("vote", new DateOnly(2026, 12, 4)), "a hidden record's bill");
        RecordRules.EndOf(BillRecordStatuses.Open, null, null, null, null, Decided(ClosingReasons.Rejected)).ShouldBe(new BillEnd("rejected", new DateOnly(2026, 12, 4)));
        RecordRules.EndOf(BillRecordStatuses.Open, null, null, null, null, Decided(ClosingReasons.Adopted)).ShouldBe(new BillEnd("adopted", new DateOnly(2026, 12, 4)));
        RecordRules.EndOf(BillRecordStatuses.Closed, ClosingReasons.Adopted, day, lateEvening, null, null).ShouldBe(new BillEnd("adopted", day));

        RecordRules.EndOf(BillRecordStatuses.Open, null, null, null, null, null).ShouldBeNull();
        RecordRules.EndOf(null, null, null, null, null, null).ShouldBeNull();
        RecordRules.EndOf(BillRecordStatuses.Rejected, null, null, null, null, null).ShouldBeNull("hidden by a moderator is not finished by the Seimas");
    }
}
