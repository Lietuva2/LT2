using Lt2.Parliament.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Domain;

/// <summary><c>parliament.bill_initiator</c>: one MP who initiated a bill (design 7.2), in the source's order.</summary>
internal sealed class BillInitiator
{
    public Guid BillId { get; set; }

    /// <summary>1 for the first MP named.</summary>
    public int Position { get; set; }

    public Guid PersonId { get; set; }
}

/// <summary>
/// Who initiated a bill (design 7.2): the MPs among "Parengė:" of its first text. The line names whoever prepared the text, the
/// Seimas, a ministry or a committee included, and no identifiers, so the MPs are those whose whole name it is.
/// </summary>
internal static class BillInitiatorRules
{
    /// <summary>Pages read in one run only for the initiators.</summary>
    public const int PerRun = 100;

    /// <summary>A bill whose page could not be read is tried again after this.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromDays(7);

    /// <summary>The MPs named in <paramref name="prepared"/>, each once, in its order.</summary>
    /// <param name="mps">The MPs by <see cref="ProposalRules.NameKey"/>, without the names two of them share.</param>
    public static IReadOnlyList<Guid> Of(string? prepared, IReadOnlyDictionary<string, Guid> mps) =>
        ProposalRules.Authors(prepared)
            .Select(name => mps.TryGetValue(ProposalRules.NameKey(name), out var id) ? id : (Guid?)null)
            .OfType<Guid>()
            .Distinct()
            .ToList();

    /// <summary>Every MP of any term by name; a name two people share is left out, since it cannot be told whose it is.</summary>
    public static async Task<IReadOnlyDictionary<string, Guid>> MpsAsync(ParliamentDb db, CancellationToken ct) =>
        (await db.People.AsNoTracking().Select(p => new { p.Id, p.FirstName, p.LastName }).ToListAsync(ct))
            .GroupBy(p => ProposalRules.NameKey(p.FirstName + " " + p.LastName), StringComparer.Ordinal)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().Id, StringComparer.Ordinal);

    /// <summary>Notes what a bill's first text says of its initiators, once: its text never names others later.</summary>
    public static void Note(ParliamentDb db, Bill bill, IReadOnlyList<Guid> people, DateTimeOffset now)
    {
        db.BillInitiators.AddRange(people.Select((person, i) => new BillInitiator { BillId = bill.Id, Position = i + 1, PersonId = person }));
        bill.InitiatorsReadAt = now;
    }
}
