using System.Globalization;
using System.Text.RegularExpressions;
using Lt2.Parliament.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Domain;

/// <summary>
/// <c>parliament.bill_initiator</c>: one of those who initiated a bill (design 7.2), in the source's order, the Government before its
/// ministry: an MP of the site (<see cref="PersonId"/>), or the <see cref="Name"/> of an institution or of an MP who is nobody's here.
/// </summary>
internal sealed class BillInitiator
{
    public Guid BillId { get; set; }

    /// <summary>1 for the first one named.</summary>
    public int Position { get; set; }

    public Guid? PersonId { get; set; }

    /// <summary>Null for an MP of the site, whose name is the MP's own.</summary>
    public string? Name { get; set; }
}

/// <summary>One of those a bill's page names: an MP of the site, or a name.</summary>
internal readonly record struct NamedInitiator(Guid? PersonId, string? Name);

/// <summary>
/// Who initiated a bill (design 7.2): "Parengė:" of its first text. The line gives no identifiers and mixes names with addresses and
/// telephone numbers, so the MPs are those whose whole name it is, and of the others only institutions are kept.
/// </summary>
internal static partial class BillInitiatorRules
{
    /// <summary>Pages read in one run only for the initiators.</summary>
    public const int PerRun = 100;

    public const int NameMaxLength = 300;

    /// <summary>A bill whose page could not be read is tried again after this.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromDays(7);

    private const string Country = "Lietuvos Respublikos ";

    private const string Government = "Vyriausybė";

    private static readonly CultureInfo Lithuanian = CultureInfo.GetCultureInfo("lt-LT");

    [GeneratedRegex(@"^Seimo nar(?:ys|ė) (?<name>.+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Mp();

    /// <summary>The institutions that can bring a bill or prepare one for the Government.</summary>
    [GeneratedRegex(@"ministerija|vyriausybė|prezident", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Institution();

    /// <summary>The Seimas's own: a later revision's page names the one that reworked the bill, not the one that brought it.</summary>
    [GeneratedRegex(@"komitetas|komisija|pirminink|seniūnų sueiga|frakcija|seimo valdyba", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SeimasBody();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    /// <summary>Those named in <paramref name="prepared"/>, each once, in its order, the Government first.</summary>
    /// <param name="mps">The MPs by <see cref="ProposalRules.NameKey"/>, without the names two of them share.</param>
    /// <param name="firstText">The line is of the bill's first text; only there does a body of the Seimas named in it initiate the bill.</param>
    public static IReadOnlyList<NamedInitiator> Of(string? prepared, IReadOnlyDictionary<string, Guid> mps, bool firstText) =>
        Parts(prepared)
            .Select(part => Read(part, mps, firstText))
            .OfType<NamedInitiator>()
            .Distinct()
            .OrderBy(i => i.Name == Government ? 0 : 1) // stable: the others keep their order
            .ToList();

    private static NamedInitiator? Read(string part, IReadOnlyDictionary<string, Guid> mps, bool firstText)
    {
        var titled = Mp().Match(part) is { Success: true } mp ? mp.Groups["name"].Value : null;
        if (mps.TryGetValue(ProposalRules.NameKey(titled ?? part), out var id))
        {
            return new NamedInitiator(id, null);
        }

        // Anyone else without "Seimo narys" may be a private person, who is never kept.
        return titled is null && !Institution().IsMatch(part) && !(firstText && SeimasBody().IsMatch(part)) ? null : new NamedInitiator(null, Short(titled ?? part));
    }

    /// <summary>
    /// The names between the commas: "Lietuvos Respublikos švietimo, mokslo ir sporto ministerija" is one, since what goes on after a comma
    /// starts with a small letter. Addresses, hidden ones too, and telephone numbers are no names.
    /// </summary>
    private static List<string> Parts(string? prepared)
    {
        var parts = new List<string>();
        foreach (var raw in (prepared ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var part = Spaces().Replace(raw, " ");
            if (!char.IsLetter(part[0]) || part.Contains('@', StringComparison.Ordinal))
            {
                continue;
            }

            if (char.IsLower(part[0]) && parts.Count > 0)
            {
                parts[^1] += ", " + part;
            }
            else
            {
                parts.Add(part);
            }
        }

        return parts;
    }

    /// <summary>"Lietuvos Respublikos aplinkos ministerija" is "Aplinkos ministerija" on a page about the Seimas; the President keeps "Respublikos".</summary>
    private static string Short(string name)
    {
        var shorter = !name.StartsWith(Country, StringComparison.OrdinalIgnoreCase) ? name
            : name.Contains("prezident", StringComparison.OrdinalIgnoreCase) ? name["Lietuvos ".Length..]
            : name[Country.Length..];
        shorter = char.ToUpper(shorter[0], Lithuanian) + shorter[1..];
        return shorter.Length > NameMaxLength ? shorter[..NameMaxLength] : shorter;
    }

    /// <summary>Every MP of any term by name; a name two people share is left out, since it cannot be told whose it is.</summary>
    public static async Task<IReadOnlyDictionary<string, Guid>> MpsAsync(ParliamentDb db, CancellationToken ct) =>
        (await db.People.AsNoTracking().Select(p => new { p.Id, p.FirstName, p.LastName }).ToListAsync(ct))
            .GroupBy(p => ProposalRules.NameKey(p.FirstName + " " + p.LastName), StringComparer.Ordinal)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().Id, StringComparer.Ordinal);

    /// <summary>Notes what a bill's first text says of its initiators, once: its text never names others later.</summary>
    public static void Note(ParliamentDb db, Bill bill, IReadOnlyList<NamedInitiator> initiators, DateTimeOffset now)
    {
        db.BillInitiators.AddRange(initiators.Select((named, i) => new BillInitiator { BillId = bill.Id, Position = i + 1, PersonId = named.PersonId, Name = named.Name }));
        bill.InitiatorsReadAt = now;
    }
}
