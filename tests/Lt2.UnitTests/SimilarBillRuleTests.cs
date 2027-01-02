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

        Of([followed], [Bill("A", "mokesčiai", "akcizai"), Bill("B", "šeima", "vaikai")]).ShouldBe(["B"], "a tag half of the bills have is not enough alone");
    }

    [Fact]
    public void One_shared_tag_is_enough_unless_more_than_a_tenth_of_the_bills_have_it()
    {
        // Each has four more tags of its own, so that the one shared is a small part of them.
        static TaggedBill[] Bills(int having) =>
            [.. Enumerable.Range(1, 100).Select(i => Bill("B" + i, [.. i <= having ? new[] { "šeima" } : [], .. Enumerable.Range(1, 4).Select(n => $"kita{i}x{n}")]))];
        static int Found(TaggedBill[] bills) => SimilarBillRules.Of([bills[0]], bills, SimilarBillRules.Weights(bills), Nothing, 50).Count;

        Found(Bills(10)).ShouldBe(9);
        Found(Bills(11)).ShouldBe(0);
    }

    [Fact]
    public void Two_shared_tags_are_enough_however_broad()
    {
        static TaggedBill With(string number) => Bill(number, "mokesčiai", "verslas", "a" + number, "b" + number, "c" + number);

        Of([With("F")], [With("A"), .. Enumerable.Range(1, 20).Select(i => Bill("V" + i, "verslas"))]).ShouldContain("A");
    }

    [Fact]
    public void Those_sharing_several_tags_come_before_those_with_one_in_common()
    {
        var followed = new[] { Bill("F", "šeima", "vaikai", "pinigai", "darželiai"), Bill("G", "miškai", "kirtimai", "medžiai", "gamta") };

        Of(followed, [Bill("A", "šeima", "būstas", "paskolos", "bankai"), Bill("B", "miškai", "kirtimai", "keliai", "statyba"), Bill("C", "šeima", "vaikai", "mokykla", "sportas")])
            .ShouldBe(["B", "C", "A"]);
    }

    [Fact]
    public void Every_shared_tag_is_given_as_the_offered_bill_has_them()
    {
        TaggedBill[] bills = [Bill("F", "vaikai", "seima", "pinigai"), Bill("A", "šeima", "pinigai", "būstas", "vaikai"), .. Enumerable.Range(1, 20).Select(i => Bill("X" + i, "kita" + i))];

        SimilarBillRules.Of([bills[0]], bills, SimilarBillRules.Weights(bills), Nothing, 5).ShouldHaveSingleItem().Tags.ShouldBe(["šeima", "pinigai", "vaikai"]);
    }

    [Fact]
    public void Followed_and_shown_bills_are_not_suggested()
    {
        Of([Bill("F", "šeima"), Bill("G", "šeima")], [Bill("F", "šeima"), Bill("G", "šeima"), Bill("A", "šeima"), Bill("B", "šeima")], except: new HashSet<string> { "A" }).ShouldBe(["B"]);
    }

    [Fact]
    public void A_bill_like_several_followed_ones_stands_once_with_the_one_it_is_most_like()
    {
        TaggedBill[] bills = [Bill("F", "šeima", "būstas"), Bill("G", "šeima", "vaikai"), Bill("A", "šeima", "vaikai"), .. Enumerable.Range(1, 20).Select(i => Bill("X" + i, "kita" + i))];

        SimilarBillRules.Of(bills[..2], bills, SimilarBillRules.Weights(bills), Nothing, 5).ShouldHaveSingleItem().LikeNumber.ShouldBe("G");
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
