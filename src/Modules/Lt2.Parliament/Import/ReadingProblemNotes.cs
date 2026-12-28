using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Import;

/// <summary>A failed or held read of an e-seimas document: its address, its day when known, why and the detail.</summary>
internal sealed record ReadingProblemNote(string Address, DateOnly? Day, string Code, string? Detail);

/// <summary>
/// Design 7.2: notes the e-seimas reads that failed or were held for <c>/seimo-duomenys</c> (<see cref="ReadingProblem"/>). The
/// same problem of the same document again on the same Vilnius day only counts once more; problems not seen for 90 days are
/// deleted.
/// </summary>
internal static class ReadingProblemNotes
{
    public static async Task NoteAsync(ParliamentDb db, TimeProvider clock, string source, IEnumerable<ReadingProblemNote> notes, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var dayStart = VilniusTime.StartOf(VilniusTime.DateOf(now));
        foreach (var p in notes)
        {
            var same = await db.ReadingProblems.FirstOrDefaultAsync(
                r => r.Source == source && r.Address == p.Address && r.Code == p.Code && r.Detail == p.Detail && r.Day == p.Day && r.FirstAt >= dayStart,
                cancellationToken);
            if (same is not null)
            {
                same.LastAt = now;
                same.Times++;
                continue;
            }

            db.ReadingProblems.Add(new ReadingProblem
            {
                Id = Ids.New(clock),
                Source = source,
                Address = p.Address,
                Day = p.Day,
                Code = p.Code,
                Detail = p.Detail,
                FirstAt = now,
                LastAt = now,
                Times = 1,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await db.ReadingProblems.Where(r => r.LastAt < now - AgendaSnapshot.Retention).ExecuteDeleteAsync(cancellationToken);
    }
}
