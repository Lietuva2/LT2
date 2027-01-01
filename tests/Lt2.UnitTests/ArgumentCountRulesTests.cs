using Lt2.Notifications.Follows;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>Design 8.24.2: which new arguments on followed bills an email counts; and 8.33.9: which proposals are news.</summary>
public sealed class ArgumentCountRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Reader = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();
    private static readonly HashSet<Guid> None = [];

    private static Follow Bill(string number, DateTimeOffset seen, DateTimeOffset? told = null) =>
        new() { UserId = Reader, Kind = "bill", Key = number, CreatedAt = Now.AddDays(-30), LastSeenAt = seen, ArgumentsToldAt = told };

    private static ILookup<string, PublishedArgument> Arguments(params (string Bill, int HoursAgo, Guid Author)[] arguments) =>
        arguments.Select(a => new PublishedArgument(Guid.NewGuid(), a.Bill, Now.AddHours(-a.HoursAgo), a.Author)).ToLookup(a => a.BillNumber);

    [Fact]
    public void Arguments_are_counted_from_the_last_visit_or_the_last_count_whichever_is_later_and_never_ones_own()
    {
        var arguments = Arguments(("XVP-1", 5, Other), ("XVP-1", 3, Other), ("XVP-1", 1, Other), ("XVP-1", 1, Reader));
        ArgumentCountRules.Of(Reader, [Bill("XVP-1", Now.AddHours(-10))], arguments, None).Listed.ShouldBe([("XVP-1", 3)]);
        ArgumentCountRules.Of(Reader, [Bill("XVP-1", Now.AddHours(-10), Now.AddHours(-4))], arguments, None).Listed.ShouldBe([("XVP-1", 2)]);
        ArgumentCountRules.Of(Reader, [Bill("XVP-1", Now.AddHours(-2), Now.AddHours(-4))], arguments, None).Listed.ShouldBe([("XVP-1", 1)]);
        ArgumentCountRules.Of(Reader, [Bill("XVP-1", Now)], arguments, None).Listed.ShouldBeEmpty("a bill with nothing new is not named");
        ArgumentCountRules.Of(Reader, [Bill("XVP-1", Now.AddHours(-10))], arguments, arguments["XVP-1"].Take(1).Select(a => a.Id).ToHashSet()).Listed
            .ShouldBe([("XVP-1", 2)], "one stood on the reader's screen");
    }

    [Fact]
    public void The_bills_with_the_most_come_first_and_at_most_ten_are_listed()
    {
        var arguments = Arguments([("XVP-20", 1, Other), ("XVP-20", 1, Other), .. Enumerable.Range(10, 10).Select(n => ("XVP-" + n, 1, Other))]);
        var follows = Enumerable.Range(10, 11).Select(n => Bill("XVP-" + n, Now.AddDays(-1))).ToList();
        var (listed, more) = ArgumentCountRules.Of(Reader, follows, arguments, None);
        listed.Count.ShouldBe(10);
        listed[0].ShouldBe(("XVP-20", 2));
        listed[1].ShouldBe(("XVP-10", 1));
        more.ShouldBeTrue();
        ArgumentCountRules.Of(Reader, follows.Take(10), arguments, None).More.ShouldBeFalse();
    }

    [Fact]
    public void A_proposal_is_news_when_registered_at_most_14_days_before_the_site_had_it_and_is_sent_within_three_days()
    {
        FollowRules.ProposalIsNews(new DateOnly(2026, 11, 17), Now).ShouldBeTrue();
        FollowRules.ProposalIsNews(new DateOnly(2026, 11, 16), Now).ShouldBeFalse();
        FollowRules.ProposalsAreSendable(Now.AddDays(-3), Now).ShouldBeTrue();
        FollowRules.ProposalsAreSendable(Now.AddDays(-3).AddMinutes(-1), Now).ShouldBeFalse();
    }

    /// <summary>The 14 days are days of the calendar: a night with an hour less or more before them moves none.</summary>
    [Theory]
    [InlineData("2026-03-30T00:30:00+03:00", "2026-03-16")]
    [InlineData("2026-03-30T23:30:00+03:00", "2026-03-16")]
    [InlineData("2026-10-26T00:30:00+02:00", "2026-10-12")]
    [InlineData("2026-10-26T23:30:00+02:00", "2026-10-12")]
    public void The_14_days_hold_after_the_clocks_change_too(string listedAt, string oldest)
    {
        var listed = DateTimeOffset.Parse(listedAt, System.Globalization.CultureInfo.InvariantCulture);
        var day = DateOnly.ParseExact(oldest, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        FollowRules.ProposalIsNews(day, listed).ShouldBeTrue();
        FollowRules.ProposalIsNews(day.AddDays(-1), listed).ShouldBeFalse();
    }
}
