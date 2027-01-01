using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>Design 8.35: a bill is one entry of "Veikla", whatever the days of what happened on it.</summary>
public sealed class BillFeedTests
{
    private static (IReadOnlyList<BillFeedEntry<(string Bill, int N)>> Bills, bool More) Of(IEnumerable<(string Bill, int N)> newestFirst, int take) =>
        BillFeed.Of(newestFirst, i => i.Bill, take);

    [Fact]
    public void A_bill_is_one_entry_where_its_newest_thing_puts_it_with_its_things_in_their_order()
    {
        var (bills, more) = Of([("XVP-0412", 1), ("XVP-0533", 2), ("xvp-0412", 3), ("XVP-0533", 4), ("XVP-0412", 5)], 10);
        more.ShouldBeFalse();
        bills.Select(b => b.BillNumber).ShouldBe(["XVP-0412", "XVP-0533"]);
        bills[0].Items.Select(i => i.N).ShouldBe([1, 3, 5]);
        bills[1].Items.Select(i => i.N).ShouldBe([2, 4]);
        bills.ShouldAllBe(b => !b.Older);
    }

    [Fact]
    public void A_page_counts_bills_and_says_whether_there_are_more()
    {
        (string, int)[] items = [("XVP-0412", 1), ("XVP-0412", 2), ("XVP-0533", 3)];
        var (one, more) = Of(items, 1);
        one.ShouldHaveSingleItem().Items.Count.ShouldBe(2);
        more.ShouldBeTrue();
        Of(items, 2).More.ShouldBeFalse();
        Of([], 2).Bills.ShouldBeEmpty();
    }

    [Fact]
    public void One_bill_holds_fifty_things_at_most_and_says_when_there_are_older()
    {
        BillFeed.PerBill.ShouldBe(50);
        Of(Enumerable.Range(1, 50).Select(n => ("XVP-0412", n)), 1).Bills[0].Older.ShouldBeFalse();
        var full = Of(Enumerable.Range(1, 51).Select(n => ("XVP-0412", n)), 1).Bills[0];
        (full.Items.Count, full.Items[^1].N, full.Older).ShouldBe((50, 50, true));
    }
}
