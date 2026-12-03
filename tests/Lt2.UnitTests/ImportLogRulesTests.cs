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

    [Fact]
    public void A_days_address_names_the_day_as_digits() =>
        ImportLogRules.DayPath(new DateOnly(2026, 12, 3)).ShouldBe("/seimo-duomenys?diena=2026-12-03");
}
