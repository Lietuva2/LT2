using Lt2.Api.Contracts.Meta;
using Lt2.Web.Client.Parliament;

namespace Lt2.UnitTests;

/// <summary>Design 7.2, "What each run brought": how the public log shows a day's runs.</summary>
public sealed class ImportLogRulesTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private static ImportLogRunResponse Run(int minutes, string status = "succeeded", bool brought = false) => new(
        Noon.AddMinutes(minutes), Noon.AddMinutes(minutes + 1), status, false, false, 20, brought ? 1 : 0, brought ? 3 : 0,
        brought ? [new ImportLogChangeResponse("vote-added", 1, [], 0)] : []);

    private static ImportLogRunResponse Failed(int minutes, string problem = "unavailable") => Run(minutes, "failed") with { Problem = problem };

    private static string Told(ImportLogLine l) => $"{l.Kind} {l.Runs.Count + l.Entries.Count}";

    [Fact]
    public void The_days_runs_that_brought_nothing_are_one_line_and_a_run_that_did_not_repeat_is_its_own()
    {
        var runs = new[] { Run(75), Run(60), Run(45, brought: true), Run(30), Failed(15), Run(0) };

        var lines = ImportLogRules.Lines(runs);

        lines.Select(Told).ShouldBe(["Quiet 4", "Run 1", "Run 1"]);
        lines[0].From.ShouldBe(Noon);
        lines[0].To.ShouldBe(Noon.AddMinutes(75));
    }

    [Fact]
    public void Runs_that_failed_for_one_reason_are_one_line_whatever_stands_between_them_newest_first_by_the_last()
    {
        var runs = new[] { Run(90, brought: true), Failed(75), Failed(60, "internal"), Run(45, brought: true), Failed(30), Failed(15) };

        var lines = ImportLogRules.Lines(runs);

        lines.Select(Told).ShouldBe(["Run 1", "FailedAlike 3", "Run 1", "Run 1"]);
        lines[1].From.ShouldBe(Noon.AddMinutes(15));
        lines[1].To.ShouldBe(Noon.AddMinutes(75));
        lines[2].Runs[0].Problem.ShouldBe("internal");
    }

    [Fact]
    public void A_failed_run_that_still_brought_something_is_never_folded()
    {
        var some = Run(30, "failed", brought: true) with { Problem = "some-unreadable" };

        ImportLogRules.Lines([some, some with { StartedAt = Noon }]).Select(Told).ShouldBe(["Run 1", "Run 1"]);
    }

    [Fact]
    public void A_run_still_running_is_never_folded_even_when_it_has_brought_nothing_yet() =>
        ImportLogRules.IsQuiet(Run(0, "running")).ShouldBeFalse();

    [Theory]
    [InlineData(0, true)]
    [InlineData(4, false)]
    public void A_run_from_before_runs_noted_what_they_brought_is_folded_only_when_it_changed_no_row(int changes, bool quiet) =>
        ImportLogRules.IsQuiet(new(Noon, Noon.AddMinutes(1), "succeeded", false, false, 20, null, changes, [])).ShouldBe(quiet);

    [Fact]
    public void A_days_address_names_the_day_as_digits() =>
        ImportLogRules.DayPath(new DateOnly(2026, 12, 3)).ShouldBe("/seimo-duomenys?diena=2026-12-03");

    private static ImportLogEntryResponse Entry(int minutes) => new(Noon.AddMinutes(minutes), "description-written", null, null, null, null, "ai");

    private static ImportLogEntryResponse Agenda(int minutes, int day = 12, int added = 0) =>
        new(Noon.AddMinutes(minutes), "agenda-entered", new DateOnly(2027, 1, day), new ImportLogAgendaResponse(53, added, 0, 0, 0), null, null, null);

    [Fact]
    public void Entries_between_two_runs_that_brought_something_are_one_block_and_a_quiet_run_does_not_split_it()
    {
        var runs = new[] { Run(60, brought: true), Run(45), Run(30), Run(15, brought: true), Run(0) };
        var entries = new[] { Entry(50), Entry(35), Entry(40), Entry(5) };

        var lines = ImportLogRules.Lines(runs, entries);

        lines.Select(Told).ShouldBe(["Run 1", "Entered 3", "Quiet 3", "Run 1", "Entered 1"]);
        lines[1].From.ShouldBe(Noon.AddMinutes(35));
        lines[1].To.ShouldBe(Noon.AddMinutes(50));
    }

    [Fact]
    public void One_agenda_read_again_without_a_change_is_one_line_and_what_stood_with_it_keeps_its_own_time()
    {
        var entries = new[] { Agenda(60), Entry(40), Agenda(45), Agenda(30, day: 14), Agenda(20, added: 2), Agenda(10) };

        var lines = ImportLogRules.Lines([], entries);

        lines.Select(Told).ShouldBe(["SameAgenda 3", "Entered 3"]);
        lines[0].From.ShouldBe(Noon.AddMinutes(10));
        lines[1].From.ShouldBe(Noon.AddMinutes(20));
        lines[1].To.ShouldBe(Noon.AddMinutes(40));
    }
}

/// <summary>Design 7.2: every kind the log names, and every kind of record another change touched, has its words.</summary>
public sealed class ImportLogWordsTests
{
    [Fact]
    public void Every_kind_of_change_and_of_record_has_its_name_in_the_page_text()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !folder.EnumerateFiles("LT2.sln").Any())
        {
            folder = folder.Parent;
        }

        var resx = System.Xml.Linq.XDocument.Load(Path.Combine(folder!.FullName, "src", "Lt2.Web", "Components", "Parliament", "ParliamentText.resx"));
        var keys = resx.Root!.Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
        string[] Values(Type type) => [.. type.GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!)];

        Values(typeof(Lt2.Vocabulary.ImportChangeKinds)).Select(k => "ImportLog.Kind." + k).Where(k => !keys.Contains(k)).ShouldBeEmpty();
        Values(typeof(Lt2.Vocabulary.ImportRecordKinds)).Select(k => "ImportLog.Record." + k).Where(k => !keys.Contains(k)).ShouldBeEmpty();
    }
}
