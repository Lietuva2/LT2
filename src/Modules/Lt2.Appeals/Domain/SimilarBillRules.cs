using Lt2.SharedKernel;

namespace Lt2.Appeals.Domain;

/// <summary>An open bill, or one a member follows, as the likeness of bills is counted from it (design 8.35.5).</summary>
/// <param name="Related">The bills of its package, as its e-seimas page lists them.</param>
/// <param name="Main">Its main committee; null while none is known.</param>
/// <param name="Committees">Every committee known to have had it, the main one included.</param>
internal sealed record TaggedBill(
    string Number, IReadOnlyList<string> Tags, bool BroadInterest = false, IReadOnlyList<string>? Related = null, string? Main = null, IReadOnlySet<string>? Committees = null)
{
    /// <summary>Its tags by their key (<see cref="TagRules.Key"/>), each once: two writings of one are one.</summary>
    public IReadOnlyDictionary<string, string> Keyed { get; } = Tags.DistinctBy(TagRules.Key).ToDictionary(TagRules.Key, t => t, StringComparer.Ordinal);
}

/// <summary>
/// Design 8.35.5 as pure functions: which open bills are like the ones a member follows. The tags decide; a tag few bills have says more than one many
/// have. Committees only move a bill up among those whose tags already say they are alike. Nothing about who follows what.
/// </summary>
internal static class SimilarBillRules
{
    /// <summary>The likeness (from 0 to 1, before the committees) that is enough by itself, with one shared tag too.</summary>
    public const double AtLeast = 0.45;

    /// <summary>A tag that at most one tagged bill in this many has is enough by itself ("šeima"); a vaguer one only with another ("valstybės_valdymas").</summary>
    public const double OneIn = 10;

    /// <summary>What the same main committee multiplies the likeness by.</summary>
    public const double SameMain = 1.1;

    /// <summary>What the same several committees, all of them, multiply it by instead: a sharper sign than one (measured 2027-01-01).</summary>
    public const double SameSeveral = 1.25;

    /// <summary>How much each tag says, by its key: the fewer of the <paramref name="bills"/> have it, the more.</summary>
    public static IReadOnlyDictionary<string, double> Weights(IReadOnlyCollection<TaggedBill> bills) =>
        bills.SelectMany(b => b.Keyed.Keys).GroupBy(t => t, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Math.Log((bills.Count + 1.0) / g.Count()), StringComparer.Ordinal);

    /// <summary>
    /// How alike two bills' tags are, from 0 (none shared) to 1 (the same): the weight of the shared ones against that of each bill's own; with every
    /// shared tag, as <paramref name="b"/> writes and orders them.
    /// </summary>
    public static (double Likeness, IReadOnlyList<string> Tags) Compare(TaggedBill a, TaggedBill b, IReadOnlyDictionary<string, double> weights)
    {
        double Weight(string key) => weights.GetValueOrDefault(key);
        double Size(TaggedBill bill) => Math.Sqrt(bill.Keyed.Keys.Sum(t => Weight(t) * Weight(t)));
        var shared = b.Tags.Where(t => a.Keyed.ContainsKey(TagRules.Key(t))).DistinctBy(TagRules.Key).ToList();
        var size = Size(a) * Size(b);
        return shared.Count == 0 || size == 0 ? (0, shared) : (shared.Sum(t => Weight(TagRules.Key(t)) * Weight(TagRules.Key(t))) / size, shared);
    }

    /// <summary>
    /// Up to <paramref name="take"/> of the <paramref name="open"/> bills like the <paramref name="followed"/> ones, none of them followed or in
    /// <paramref name="except"/>, each with the followed bill it is most like, the most alike first: those nearly the same or sharing several tags come
    /// before those with one in common. One package gives one bill; of two equally alike, the one marked "Aktualus" comes first.
    /// </summary>
    public static IReadOnlyList<SimilarBill> Of(
        IReadOnlyCollection<TaggedBill> followed, IReadOnlyCollection<TaggedBill> open, IReadOnlyDictionary<string, double> weights, IReadOnlySet<string> except, int take)
    {
        var alike = open
            .Where(b => !except.Contains(b.Number) && followed.All(f => f.Number != b.Number))
            .Select(b => followed.Select(f => Match(f, b, weights)).OfType<Alike>()
                .OrderByDescending(m => m.Close).ThenByDescending(m => m.Likeness).ThenBy(m => m.Like, StringComparer.Ordinal).FirstOrDefault())
            .OfType<Alike>()
            .OrderByDescending(m => m.Close).ThenByDescending(m => m.Likeness)
            .ThenByDescending(m => m.Bill.BroadInterest)
            .ThenBy(m => m.Bill.Number, StringComparer.Ordinal);
        var chosen = new List<Alike>();
        foreach (var next in alike)
        {
            if (chosen.Count == take)
            {
                break;
            }

            if (chosen.All(c => !OfOnePackage(c.Bill, next.Bill)))
            {
                chosen.Add(next);
            }
        }

        return chosen.Select(c => new SimilarBill(c.Bill.Number, c.Like, c.Tags)).ToList();
    }

    /// <summary>An open bill beside the followed one it is like.</summary>
    /// <param name="Close">Nearly the same tags, or several shared: before any that has one tag in common.</param>
    /// <param name="Likeness">With the committees counted in.</param>
    private sealed record Alike(TaggedBill Bill, string Like, bool Close, double Likeness, IReadOnlyList<string> Tags);

    /// <summary>The two as alike; null when they share nothing, or only one tag so vague that it says nothing alone.</summary>
    private static Alike? Match(TaggedBill followed, TaggedBill open, IReadOnlyDictionary<string, double> weights)
    {
        var (likeness, tags) = Compare(followed, open, weights);
        var close = likeness >= AtLeast || tags.Count > 1;
        return close || (tags.Count == 1 && weights.GetValueOrDefault(TagRules.Key(tags[0])) >= Math.Log(OneIn))
            ? new Alike(open, followed.Number, close, likeness * Committees(followed, open), tags)
            : null;
    }

    private static bool OfOnePackage(TaggedBill a, TaggedBill b) => a.Related?.Contains(b.Number) == true || b.Related?.Contains(a.Number) == true;

    private static double Committees(TaggedBill a, TaggedBill b) =>
        a.Committees is { Count: > 1 } all && b.Committees is { } others && all.SetEquals(others) ? SameSeveral
        : a.Main is not null && a.Main == b.Main ? SameMain
        : 1;
}
