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

    [Fact]
    public void Runs_in_a_row_that_succeeded_and_brought_nothing_are_one_line_and_every_other_run_is_its_own()
    {
        // Newest first, as the API sends them.
        var runs = new[] { Run(75), Run(60), Run(45, brought: true), Run(30), Run(15, "failed"), Run(0) };

        var lines = ImportLogRules.Lines(runs);

        lines.Select(l => l.Run is null ? $"quiet {l.Quiet.Count}" : l.Run.Status).ShouldBe(
            ["quiet 2", "succeeded", "quiet 1", "failed", "quiet 1"]);
        lines[0].From.ShouldBe(Noon.AddMinutes(60));
        lines[0].To.ShouldBe(Noon.AddMinutes(75));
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

    [Fact]
    public void Entries_between_two_runs_that_brought_something_are_one_block_with_the_quiet_runs_among_them_and_older_quiet_runs_follow_it()
    {
        var runs = new[] { Run(60, brought: true), Run(45), Run(30), Run(15), Run(0, brought: true) };
        var entries = new[] { Entry(50), Entry(35), Entry(40) };

        var lines = ImportLogRules.Lines(runs, entries);

        lines.Select(l => l.Run is not null ? "run" : l.Entries.Count > 0 ? $"block {l.Entries.Count} quiet {l.Quiet.Count}" : $"quiet {l.Quiet.Count}")
            .ShouldBe(["run", "block 3 quiet 1", "quiet 2", "run"]);
        lines[1].From.ShouldBe(Noon.AddMinutes(35));
        lines[1].To.ShouldBe(Noon.AddMinutes(50));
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
