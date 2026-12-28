using Lt2.DemoData;
using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>The invented agendas of the local stack (<c>--demo-appeal</c>, <c>tools/standin_overlay.py</c>) are days staff could enter.</summary>
public sealed class DemoAgendaTests
{
    [Fact]
    public void Every_line_of_the_four_days_is_accepted_and_the_first_day_leads_with_the_demonstration_bills()
    {
        var days = DemoAgenda.Agendas().Select(AgendaEntryRules.Parse).ToList();

        days.Count.ShouldBe(4);
        days.ShouldAllBe(d => d.Refused.Count == 0 && d.Lines.Count >= 30 && d.Lines.All(l => l.Stage != null));
        days[0].Lines.Take(4).Select(l => l.Number).ShouldBe(["XVP-0412", "XVP-0533", "XVP-0618", "XVP-0777"]);
    }

    [Fact]
    public void The_days_are_the_next_tuesdays_and_thursdays_at_least_two_days_ahead()
    {
        // A Sunday: Tuesday is two days ahead. A Monday: Tuesday is too near.
        DemoAgenda.SittingDays(new DateOnly(2026, 12, 27), 4)
            .ShouldBe([new DateOnly(2026, 12, 29), new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 5), new DateOnly(2027, 1, 7)]);
        DemoAgenda.SittingDays(new DateOnly(2026, 12, 28), 1).ShouldBe([new DateOnly(2026, 12, 31)]);
        AgendaEntryRules.DayAccepted(DemoAgenda.SittingDays(new DateOnly(2026, 12, 28), 4)[^1], new DateOnly(2026, 12, 28)).ShouldBeTrue();
    }
}
