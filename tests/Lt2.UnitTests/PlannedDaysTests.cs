using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Infrastructure;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.4, "Where the date comes from" (owner, 2026-12-04): the days a bill is planned on, from its rows in force. A bill on
/// two days' agendas (svarstymas on Tuesday, priėmimas on Thursday) is on both, the earliest first; a moderator's row decides
/// alone; an approved day stands; between the entered agenda and the watcher the source seen last gives the other days.
/// </summary>
public sealed class PlannedDaysTests
{
    private static readonly DateOnly Tuesday = new(2026, 12, 8);
    private static readonly DateOnly Thursday = new(2026, 12, 10);
    private static readonly DateTimeOffset Morning = new(2026, 12, 4, 5, 0, 0, TimeSpan.Zero);

    private static PlannedItem Row(DateOnly day, string source, string? stage, int minutes) => new()
    {
        Id = Guid.NewGuid(),
        BillNumber = "XVP-0412",
        PlannedDate = day,
        Stage = stage,
        Source = source,
        FirstSeen = Morning,
        LastSeen = Morning.AddMinutes(minutes),
    };

    private static List<(DateOnly, string?)> Days(params PlannedItem[] rows) =>
        PlannedAgenda.Days(rows).Select(r => (r.PlannedDate, r.Stage)).ToList();

    [Fact]
    public void A_bill_entered_on_two_days_is_on_both_the_earliest_first_whichever_was_entered_last()
    {
        Days(Row(Thursday, PlannedSources.Entry, "adoption", 5), Row(Tuesday, PlannedSources.Entry, "consideration", 1))
            .ShouldBe([(Tuesday, "consideration"), (Thursday, "adoption")]);
    }

    [Fact]
    public void A_moderators_row_decides_alone()
    {
        Days(Row(Tuesday, PlannedSources.Entry, "consideration", 9), Row(Thursday, PlannedSources.Moderator, "adoption", 1))
            .ShouldBe([(Thursday, "adoption")]);
    }

    [Fact]
    public void An_approved_day_stands_beside_the_other_days_of_the_draft()
    {
        Days(Row(Tuesday, PlannedSources.Approved, "consideration", 1), Row(Thursday, PlannedSources.Entry, "adoption", 0))
            .ShouldBe([(Tuesday, "consideration"), (Thursday, "adoption")]);
    }

    [Fact]
    public void Between_the_entered_agenda_and_the_watcher_the_one_seen_last_gives_the_days()
    {
        Days(Row(Tuesday, PlannedSources.Agenda, "consideration", 1), Row(Thursday, PlannedSources.Entry, "adoption", 5))
            .ShouldBe([(Thursday, "adoption")], "the watcher's older day is not kept beside the entered one");
        Days(Row(Tuesday, PlannedSources.Agenda, "consideration", 9), Row(Thursday, PlannedSources.Entry, "adoption", 5))
            .ShouldBe([(Tuesday, "consideration")]);
    }

    [Fact]
    public void Within_a_day_the_row_seen_last_counts()
    {
        Days(Row(Tuesday, PlannedSources.Entry, "consideration", 1), Row(Tuesday, PlannedSources.Entry, "adoption", 3))
            .ShouldBe([(Tuesday, "adoption")]);
    }
}
