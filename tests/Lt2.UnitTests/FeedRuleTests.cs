using Lt2.Notifications;
using Lt2.Notifications.Follows;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>Design 8.35.1, the rules of "Naujienos" as pure functions.</summary>
public sealed class FeedRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 8, 0, 0, TimeSpan.Zero);

    private static NewsItem Item(string kind, DateTimeOffset at, string bill = "XVP-0412") => new(kind, at, bill, NewsTarget.Bill(bill));

    [Fact]
    public void The_news_reach_thirty_days_back_and_never_ahead()
    {
        FeedRules.Period.ShouldBe(TimeSpan.FromDays(30));
        var kept = FeedRules.Ordered(
            [Item("voted", Now.AddDays(-30)), Item("voted", Now.AddDays(-30).AddSeconds(-1)), Item("planned", Now), Item("planned", Now.AddSeconds(1))],
            Now - FeedRules.Period, Now);
        kept.Select(n => n.At).ShouldBe([Now, Now.AddDays(-30)]);
    }

    [Fact]
    public void The_newest_stand_first_and_those_of_one_moment_keep_one_order()
    {
        var one = Item("planned", Now.AddDays(-1));
        var two = Item("planned", Now.AddDays(-1), "XVP-0533");
        var three = Item("voted", Now.AddDays(-1));
        var newest = Item("voted", Now.AddHours(-1), "XVP-0618");
        FeedRules.Ordered([three, two, one, newest], Now.AddDays(-30), Now).ShouldBe([newest, one, two, three]);
        FeedRules.Ordered([one, two, newest, three], Now.AddDays(-30), Now).ShouldBe([newest, one, two, three]);
    }

    [Fact]
    public void A_text_is_named_by_its_id_and_a_bill_by_its_number()
    {
        var id = Guid.NewGuid();
        var target = NewsTarget.Of(NewsTargets.Comment, id);
        target.TextId.ShouldBe(id);
        target.Kind.ShouldBe("comment");
        NewsTarget.Bill("XVP-0412").ShouldBe(new NewsTarget("bill", "XVP-0412"));
    }
}
