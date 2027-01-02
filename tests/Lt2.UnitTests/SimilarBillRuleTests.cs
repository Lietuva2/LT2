using Lt2.Appeals.Domain;

namespace Lt2.UnitTests;

/// <summary>Which open bills are like the followed ones (design 8.35.5).</summary>
public sealed class SimilarBillRuleTests
{
    private static readonly IReadOnlySet<string> Nothing = new HashSet<string>();

    private static TaggedBill Bill(string number, params string[] tags) => new(number, tags);

    private static List<string> Of(TaggedBill[] followed, TaggedBill[] open, int take = 5, IReadOnlySet<string>? except = null)
    {
        // Enough unlike bills that a tag of a few says something, and "mokesčiai" a broad one.
        var others = Enumerable.Range(1, 40).Select(i => Bill("X-" + i, i <= 20 ? "mokesčiai" : "kita" + i)).ToList();
        return SimilarBillRules.Of(followed, [.. open, .. others], SimilarBillRules.Weights([.. followed, .. open, .. others]), except ?? Nothing, take).Select(b => b.Number).ToList();
    }

    [Fact]
    public void A_shared_rare_tag_says_more_than_a_shared_broad_one()
    {
        var followed = Bill("F", "mokesčiai", "šeima");

        Of([followed], [Bill("A", "mokesčiai", "akcizai"), Bill("B", "šeima", "vaikai")]).ShouldBe(["B"], "the broad tag alone is not enough");
    }

    [Fact]
    public void Followed_and_shown_bills_are_not_suggested()
    {
        Of([Bill("F", "šeima"), Bill("G", "šeima")], [Bill("F", "šeima"), Bill("G", "šeima"), Bill("A", "šeima"), Bill("B", "šeima")], except: new HashSet<string> { "A" }).ShouldBe(["B"]);
    }

    [Fact]
    public void Each_followed_bill_gives_its_most_alike_in_turn()
    {
        var found = Of(
            [Bill("F", "šeima"), Bill("G", "miškai")],
            [Bill("A1", "šeima"), Bill("A2", "šeima"), Bill("A3", "šeima"), Bill("B1", "miškai"), Bill("B2", "miškai")], take: 4);

        found.Count(n => n[0] == 'A').ShouldBe(2);
        found.Count(n => n[0] == 'B').ShouldBe(2);
    }

    [Fact]
    public void One_package_gives_one_bill()
    {
        var a = new TaggedBill("A", ["šeima"], Related: ["B"]);

        Of([Bill("F", "šeima")], [a, Bill("B", "šeima"), Bill("C", "šeima")]).ShouldBe(["A", "C"]);
    }

    [Fact]
    public void Aktualus_comes_first_of_two_equally_alike()
    {
        Of([Bill("F", "šeima")], [Bill("A", "šeima"), new TaggedBill("B", ["šeima"], BroadInterest: true)]).ShouldBe(["B", "A"]);
    }

    [Fact]
    public void The_same_committees_move_a_bill_up_and_never_make_one_alike()
    {
        static IReadOnlySet<string> Set(params string[] slugs) => slugs.ToHashSet();
        var followed = new TaggedBill("F", ["šeima"], Main: "teises", Committees: Set("teises", "biudzeto"));
        var open = new[]
        {
            Bill("A", "šeima"),
            new TaggedBill("B", ["šeima"], Main: "teises", Committees: Set("teises")),
            new TaggedBill("C", ["šeima"], Main: "biudzeto", Committees: Set("teises", "biudzeto")),
            new TaggedBill("D", ["sportas"], Main: "teises", Committees: Set("teises", "biudzeto")),
        };

        Of([followed], open).ShouldBe(["C", "B", "A"]);
    }

    [Fact]
    public void Two_writings_of_a_tag_are_one()
    {
        Of([Bill("F", "seima")], [Bill("A", "šeima"), Bill("B", "Šeima", "atliekos")]).ShouldBe(["A", "B"]);
    }

    [Fact]
    public void Without_tags_nothing_is_alike()
    {
        Of([Bill("F")], [Bill("A"), Bill("B", "šeima")]).ShouldBeEmpty();
        Of([], [Bill("A", "šeima")]).ShouldBeEmpty();
    }
}
