using Lt2.Api.Contracts.Parliament;
using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.4, "The approved agenda" (owner, 2026-11-29): once the open data lists a sitting's approved agenda, the day's bills
/// are read from it.
/// </summary>
public sealed class ApprovedAgendaRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 1);

    [Fact]
    public void A_bill_is_listed_once_at_the_furthest_stage_its_day_lists_in_the_place_of_its_first_item()
    {
        var bills = ApprovedAgendaRules.Bills(
        [
            ("XVP-0533", "Pateikimas"),
            ("XVP-0412", "Pateikimas"),
            ("XVP-0600", null),
            ("XVP-0412", "Svarstymas"),
            ("XVP-0412", "Priėmimas"),
        ]);

        bills.Select(b => (b.Line, b.Number, b.Stage)).ShouldBe(
        [
            (1, "XVP-0533", BillStages.Presentation),
            (2, "XVP-0412", BillStages.Adoption),
            (3, "XVP-0600", null),
        ]);
    }

    [Fact]
    public void An_item_without_a_bill_is_left_out()
    {
        ApprovedAgendaRules.Bills([(null, "Pateikimas"), ("", null)]).ShouldBeEmpty();
    }

    [Fact]
    public void Only_the_agendas_of_a_day_today_or_later_whose_sitting_started_and_that_list_a_bill_decide_the_day()
    {
        ApprovedAgendaRules.Decides(Today, Today, started: true, 3).ShouldBeTrue();
        ApprovedAgendaRules.Decides(Today.AddDays(2), Today, started: true, 1).ShouldBeTrue();
        ApprovedAgendaRules.Decides(Today.AddDays(-1), Today, started: true, 3).ShouldBeFalse();
        ApprovedAgendaRules.Decides(Today, Today, started: true, 0).ShouldBeFalse();
    }

    [Fact]
    public void A_proposed_agenda_does_not_decide_the_day_before_a_sitting_of_the_day_starts()
    {
        ApprovedAgendaRules.Decides(Today, Today, started: false, 42).ShouldBeFalse();
        ApprovedAgendaRules.Decides(Today.AddDays(2), Today, started: false, 1).ShouldBeFalse();
    }

    [Fact]
    public void The_changes_are_the_approved_bills_the_draft_lacked_and_the_drafts_bills_the_approval_left_out()
    {
        var changes = ApprovedAgendaRules.Changes(["XVP-0533", "XVP-0412", "XVP-0600"], ["XVP-0700", "XVP-0412", "XVP-0650"]);
        changes.ShouldNotBeNull();
        changes.Value.Added.ShouldBe(["XVP-0650", "XVP-0700"]);
        changes.Value.Dropped.ShouldBe(["XVP-0533", "XVP-0600"]);
        ApprovedAgendaRules.Changes(["XVP-0412"], ["XVP-0412"])!.Value.Added.ShouldBeEmpty();
    }

    [Fact]
    public void A_day_without_a_draft_has_no_changes_to_show()
    {
        ApprovedAgendaRules.Changes([], ["XVP-0412"]).ShouldBeNull();
    }
}
