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
    public void A_bill_is_listed_once_at_the_furthest_stage_its_day_lists()
    {
        var bills = ApprovedAgendaRules.Bills(
        [
            ("XVP-0533", "Pateikimas"),
            ("XVP-0412", "Pateikimas"),
            ("XVP-0412", "Svarstymas"),
            ("XVP-0412", "Priėmimas"),
            ("XVP-0600", null),
        ]);

        bills.Select(b => (b.Number, b.Stage)).ShouldBe(
        [
            ("XVP-0412", BillStages.Adoption),
            ("XVP-0533", BillStages.Presentation),
            ("XVP-0600", null),
        ]);
    }

    [Fact]
    public void An_item_without_a_bill_is_left_out()
    {
        ApprovedAgendaRules.Bills([(null, "Pateikimas"), ("", null)]).ShouldBeEmpty();
    }

    [Fact]
    public void Only_an_agenda_of_today_or_later_with_a_bill_decides_the_day()
    {
        ApprovedAgendaRules.Decides(Today, Today, 3).ShouldBeTrue();
        ApprovedAgendaRules.Decides(Today.AddDays(2), Today, 1).ShouldBeTrue();
        ApprovedAgendaRules.Decides(Today.AddDays(-1), Today, 3).ShouldBeFalse();
        ApprovedAgendaRules.Decides(Today, Today, 0).ShouldBeFalse();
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
