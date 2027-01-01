namespace Lt2.SharedKernel;

/// <summary>One bill's entry in a list of things that happened (design 8.35).</summary>
/// <param name="Items">What happened on the bill, the newest first.</param>
/// <param name="Older">There is more than the entry holds (<see cref="BillFeed.PerBill"/>).</param>
public sealed record BillFeedEntry<T>(string BillNumber, IReadOnlyList<T> Items, bool Older);

/// <summary>"Veikla" as pure functions (design 8.35): a bill is one entry, whatever the days of what happened on it.</summary>
public static class BillFeed
{
    /// <summary>The most one bill's entry holds; what is older is on the bill's page.</summary>
    public const int PerBill = 50;

    /// <summary>
    /// The first <paramref name="take"/> bills, a bill standing where the newest thing on it puts it, each with its things in the order
    /// given, and whether there are more bills.
    /// </summary>
    public static (IReadOnlyList<BillFeedEntry<T>> Bills, bool More) Of<T>(IEnumerable<T> newestFirst, Func<T, string> bill, int take)
    {
        // GroupBy keeps the order in which each bill first comes, and the order within it.
        var bills = newestFirst.GroupBy(bill, StringComparer.OrdinalIgnoreCase).ToList();
        return (bills.Take(take).Select(b => new BillFeedEntry<T>(b.Key, b.Take(PerBill).ToList(), b.Skip(PerBill).Any())).ToList(), bills.Count > take);
    }
}
