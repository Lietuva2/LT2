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
    /// <summary>The least likeness (from 0 to 1, before the committees) that counts as alike: below it the shared tag is mostly a broad one.</summary>
    public const double AtLeast = 0.45;

    /// <summary>What the same main committee multiplies the likeness by.</summary>
    public const double SameMain = 1.1;

    /// <summary>What the same several committees, all of them, multiply it by instead: a sharper sign than one (measured 2027-01-01).</summary>
    public const double SameSeveral = 1.25;

    /// <summary>How much each tag says, by its key: the fewer of the <paramref name="bills"/> have it, the more.</summary>
    public static IReadOnlyDictionary<string, double> Weights(IReadOnlyCollection<TaggedBill> bills) =>
        bills.SelectMany(b => b.Keyed.Keys).GroupBy(t => t, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Math.Log((bills.Count + 1.0) / g.Count()), StringComparer.Ordinal);

    /// <summary>
    /// How alike two bills' tags are, from 0 (none shared) to 1 (the same): the weight of the shared ones against that of each bill's own; with the
    /// shared tag that says the most, as <paramref name="b"/> writes it, null when there is none.
    /// </summary>
    public static (double Likeness, string? Tag) Compare(TaggedBill a, TaggedBill b, IReadOnlyDictionary<string, double> weights)
    {
        double Weight(string key) => weights.GetValueOrDefault(key);
        double Size(TaggedBill bill) => Math.Sqrt(bill.Keyed.Keys.Sum(t => Weight(t) * Weight(t)));
        var shared = a.Keyed.Keys.Where(b.Keyed.ContainsKey).ToList();
        var size = Size(a) * Size(b);
        return shared.Count == 0 || size == 0 ? (0, null) : (shared.Sum(t => Weight(t) * Weight(t)) / size, b.Keyed[shared.MaxBy(Weight)!]);
    }

    /// <summary>
    /// Up to <paramref name="take"/> of the <paramref name="open"/> bills like the <paramref name="followed"/> ones, none of them followed or in
    /// <paramref name="except"/>: each followed bill gives its most alike in turn, so that one subject does not fill the list, and one package gives one bill.
    /// Of two equally alike, the one marked "Aktualus" comes first.
    /// </summary>
    public static IReadOnlyList<SimilarBill> Of(
        IReadOnlyCollection<TaggedBill> followed, IReadOnlyCollection<TaggedBill> open, IReadOnlyDictionary<string, double> weights, IReadOnlySet<string> except, int take)
    {
        var offered = open.Where(b => !except.Contains(b.Number) && followed.All(f => f.Number != b.Number)).ToList();
        var queues = followed
            .Select(f => offered
                .Select(b => (Bill: b, Like: Compare(f, b, weights)))
                .Where(x => x.Like.Likeness >= AtLeast)
                .OrderByDescending(x => x.Like.Likeness * Committees(f, x.Bill))
                .ThenByDescending(x => x.Bill.BroadInterest)
                .ThenBy(x => x.Bill.Number, StringComparer.Ordinal)
                .Select(x => (x.Bill, Likeness: x.Like.Likeness * Committees(f, x.Bill), Similar: new SimilarBill(x.Bill.Number, f.Number, x.Like.Tag!)))
                .ToList())
            .Where(q => q.Count > 0)
            .OrderByDescending(q => q[0].Likeness).ThenBy(q => q[0].Similar.LikeNumber, StringComparer.Ordinal)
            .Select(q => new Queue<(TaggedBill Bill, double Likeness, SimilarBill Similar)>(q))
            .ToList();
        var chosen = new List<(TaggedBill Bill, SimilarBill Similar)>();
        while (chosen.Count < take && queues.Any(q => q.Count > 0))
        {
            foreach (var queue in queues.Where(_ => chosen.Count < take))
            {
                while (queue.TryDequeue(out var next))
                {
                    if (chosen.All(c => c.Bill.Number != next.Bill.Number && !OfOnePackage(c.Bill, next.Bill)))
                    {
                        chosen.Add((next.Bill, next.Similar));
                        break;
                    }
                }
            }
        }

        return chosen.Select(c => c.Similar).ToList();
    }

    private static bool OfOnePackage(TaggedBill a, TaggedBill b) => a.Related?.Contains(b.Number) == true || b.Related?.Contains(a.Number) == true;

    private static double Committees(TaggedBill a, TaggedBill b) =>
        a.Committees is { Count: > 1 } all && b.Committees is { } others && all.SetEquals(others) ? SameSeveral
        : a.Main is not null && a.Main == b.Main ? SameMain
        : 1;
}
