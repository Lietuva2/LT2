using Lt2.Notifications;
using Lt2.Notifications.Follows;
using Lt2.SharedKernel;
using Lt2.Vocabulary;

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

    /// <summary>A followed member's comment under the person's own argument comes from both sources.</summary>
    [Fact]
    public void One_comment_is_one_piece_of_news_and_two_things_about_one_proposal_are_two()
    {
        var (comment, another, proposal) = (NewsTarget.Of(NewsTargets.Comment, Guid.NewGuid()), NewsTarget.Of(NewsTargets.Comment, Guid.NewGuid()), NewsTarget.Of(NewsTargets.Proposal, Guid.NewGuid()));
        NewsItem[] news =
        [
            new(NewsKinds.Comment, Now, "XVP-0412", comment), new(NewsKinds.Commented, Now, "XVP-0412", comment), new(NewsKinds.Comment, Now, "XVP-0412", another),
            new(NewsKinds.Proposal, Now, "XVP-0412", proposal), new(NewsKinds.Proposal, Now.AddDays(-1), "XVP-0412", proposal),
        ];
        FeedRules.Once(news).ShouldBe([news[1], news[2], news[3], news[4]], "the one under the person's argument stays, as that");
    }

    [Fact]
    public void A_comment_under_an_MPs_answer_that_names_their_proposal_is_told_once_with_the_proposal()
    {
        var comment = NewsTarget.Of(NewsTargets.Comment, Guid.NewGuid());
        var argument = NewsTarget.Of(NewsTargets.Reason, Guid.NewGuid());
        NamedProposal[] proposals = [new(Guid.NewGuid(), "", false)];
        NewsItem[] news =
        [
            new(NewsKinds.ProposalNamed, Now, "XVP-0412", comment) { Proposals = proposals }, new(NewsKinds.AnswerCommented, Now, "XVP-0412", comment), new(NewsKinds.Comment, Now, "XVP-0412", comment),
            new(NewsKinds.Argument, Now, "XVP-0412", argument), new(NewsKinds.ProposalNamed, Now, "XVP-0412", argument) { Proposals = proposals },
        ];
        FeedRules.Once(news).Select(n => (n.Kind, n.Target, Named: n.Proposals.Count)).ShouldBe([("answer-commented", comment, 1), ("proposal-named", argument, 1)]);
    }

    [Fact]
    public void News_are_new_until_all_of_them_are_seen_but_not_to_someone_who_has_seen_none()
    {
        var (one, two, earlier) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        NewsSeenRules.IsNew([one], new HashSet<Guid>()).ShouldBeFalse("on the first visit everything would be marked");
        NewsSeenRules.IsUnseen([one], new HashSet<Guid>()).ShouldBeTrue();
        NewsSeenRules.IsNew([one], new HashSet<Guid> { earlier }).ShouldBeTrue();
        NewsSeenRules.IsNew([one, two], new HashSet<Guid> { one }).ShouldBeTrue("proposals registered later the same day");
        NewsSeenRules.IsNew([one, two], new HashSet<Guid> { one, two }).ShouldBeFalse();
    }

    [Fact]
    public void What_is_seen_during_a_visit_keeps_its_mark_until_the_next_one()
    {
        var (earlier, during) = (Guid.NewGuid(), Guid.NewGuid());
        var visit = NewsSeenRules.VisitOf(null, Now);
        var seen = new Dictionary<Guid, DateTimeOffset> { [earlier] = Now.AddDays(-1), [during] = Now.AddMinutes(2) };
        NewsSeenRules.Before(seen, NewsSeenRules.VisitOf(visit, Now.AddMinutes(5))).ShouldBe([earlier], ignoreOrder: true);
        NewsSeenRules.Before(seen, NewsSeenRules.VisitOf(null, Now.AddMinutes(5))).Count.ShouldBe(2);
        NewsSeenRules.VisitOf(visit, Now.AddHours(2)).ShouldBe(NewsSeenRules.VisitOf(null, Now.AddHours(2)), "an address opened later is a new visit");
        NewsSeenRules.VisitOf(Now.AddDays(1), Now).ShouldBe(visit);
    }

    [Fact]
    public void A_text_has_one_code_whatever_event_tells_it_and_another_bills_event_another_code()
    {
        var id = Guid.NewGuid();
        NewsCodes.Of(new BillEvent { Kind = BillEventKinds.Member, BillNumber = "XVP-0412", Key = FollowRules.IdKey(id) }).ShouldBe(NewsCodes.Text(id));
        new NewsItem(NewsKinds.Commented, Now, "XVP-0412", NewsTarget.Of(NewsTargets.Comment, id)).Codes.ShouldBe([NewsCodes.Text(id)]);
        NewsCodes.Of(BillEventKinds.Planned, "XVP-0412", "2026-12-01").ShouldNotBe(NewsCodes.Of(BillEventKinds.Planned, "XVP-0533", "2026-12-01"));
        NewsCodes.Of(BillEventKinds.Planned, "XVP-0412", "2026-12-01").ShouldNotBe(NewsCodes.Of(BillEventKinds.Planned, "XVP-0412", "2026-12-08"));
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
