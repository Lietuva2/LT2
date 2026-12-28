using Lt2.Parliament;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;

namespace Lt2.DemoData;

/// <summary>
/// Part of <c>--demo-appeal</c>: the invented agendas of the next four sitting days (Tuesdays and Thursdays at least two days
/// ahead), saved as staff enter a day's agenda (design 8.4). The lines are in <c>DemoAgenda.txt</c>, which
/// <c>tools/standin_overlay.py</c> writes with the votes that brought those bills there. Each run dates them from that day.
/// </summary>
public static class DemoAgenda
{
    /// <summary>The invented document the days name; there is no such page.</summary>
    private const string Document = "https://e-seimas.lrs.lt/pavyzdys";

    /// <summary>Saves the days and returns them, under the refusals of <see cref="DemoAppeal"/>.</summary>
    public static async Task<IReadOnlyList<DateOnly>> RunAsync(IConfiguration configuration, string connectionString, TimeProvider clock, CancellationToken cancellationToken)
    {
        await DemoAppeal.RefuseElsewhereAsync(configuration, connectionString, cancellationToken);
        await using var modules = DemoModules.Open(connectionString, clock);
        var agendas = Agendas();
        var days = SittingDays(VilniusTime.Today(modules.Clock), agendas.Count);
        await using var scope = modules.Scope();
        var entries = DemoModules.Get<IAgendaEntries>(scope);
        foreach (var (day, lines) in days.Zip(agendas))
        {
            var saved = await entries.SaveAsync(day, Document, lines, staff: null, cancellationToken);
            if (!saved.IsSuccess)
            {
                throw new InvalidOperationException($"The invented agenda of {day:yyyy-MM-dd} was refused: {saved.Error!.Code}.");
            }
        }

        return days;
    }

    /// <summary>The first <paramref name="count"/> Tuesdays and Thursdays at least two days after <paramref name="today"/>.</summary>
    public static IReadOnlyList<DateOnly> SittingDays(DateOnly today, int count) =>
        Enumerable.Range(2, 7 * count).Select(today.AddDays).Where(d => d.DayOfWeek is DayOfWeek.Tuesday or DayOfWeek.Thursday).Take(count).ToList();

    /// <summary>Each day's lines (<c>number | stage | title</c>), in the file's order; a day starts at its <c>#</c> line.</summary>
    public static IReadOnlyList<string> Agendas()
    {
        using var stream = typeof(DemoAgenda).Assembly.GetManifestResourceStream("DemoAgenda.txt")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Split("\n# ").Skip(1).Select(d => d[(d.IndexOf('\n', StringComparison.Ordinal) + 1)..].TrimEnd()).ToList();
    }
}
