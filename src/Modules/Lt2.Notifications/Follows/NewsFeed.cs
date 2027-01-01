using System.Globalization;
using Lt2.Notifications.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// <see cref="INewsFeed"/> (design 8.35.1): what happened lately to what one member follows, read afresh from the same sources as
/// the follow emails, and for an MP's account or office what concerns the MP's own bills, proposals and answers; so what no longer holds (a text hidden, a day moved, a profile switched off) is not there. Nothing is stored of
/// it but what stood on the person's screen (<see cref="NewsSeen"/>). It does not ask the switches of "Pranešimai", which are about emails and
/// phones. Nothing about anyone's side, and no log line.
/// </summary>
internal sealed class NewsFeed(
    IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IPlannedAgenda agenda, ICommitteeAgenda committees, IRecordClosureFeed closures,
    IBillProposals proposals, IProposalSupporters supporters, IMpResponseFeed responses, IMpDirectory mps, IMpLinks links,
    IOrganisationDirectory organisations, IPublicProfiles profiles, IMemberTexts texts, ICommentFeed comments, IBillInitiators initiators, IMpTextFeed mpTexts, IMpTags tags, IMemberTags memberTags, NewsSeenStore seenNews,
    TimeProvider clock) : INewsFeed
{
    private static readonly StringComparer LithuanianOrder = StringComparer.Create(CultureInfo.GetCultureInfo("lt-LT"), false);

    public async Task<NewsPage> OfMemberAsync(Guid userId, NewsRead read, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var since = now - FeedRules.Period;
        var reader = await ReaderAsync(userId, cancellationToken);
        var news = new List<NewsItem>();
        if (reader.Numbers.Count > 0)
        {
            news.AddRange(await OfBillsAsync(reader.Numbers, since, now, cancellationToken));
        }

        news.AddRange(await TextsAsync(reader, since, now, cancellationToken));
        var made = reader.Made.Select(p => p.ProposalId).ToList();
        news.AddRange(await BecameAsync(NewsKinds.OwnProposal, reader.Made, reader.Numbers, since, now, cancellationToken));
        var supported = (await supporters.OfMemberAsync(userId, cancellationToken)).Where(p => !made.Contains(p.ProposalId)).Select(p => (p.ProposalId, p.BillNumber)).ToList();
        news.AddRange(await BecameAsync(NewsKinds.Proposal, supported, reader.Numbers, since, now, cancellationToken));

        var seen = await seenNews.OfMemberAsync(userId, cancellationToken);
        var visit = NewsSeenRules.VisitOf(read.Visit, now);
        var before = NewsSeenRules.Before(seen, visit);
        bool IsNew(NewsItem n) => NewsSeenRules.IsNew(n.Codes, before);
        var ordered = FeedRules.Ordered(FeedRules.Once(news), since, now).ToList();
        var onlyNew = read.OnlyNew && before.Count > 0;
        var (shown, more) = BillFeed.Of(onlyNew ? ordered.Where(IsNew) : ordered, n => n.BillNumber, read.Take);
        // What only the shown news need is read for all of them at once.
        var told = (await WithPeopleAsync(await WithProposalsAsync(shown.SelectMany(b => b.Items).ToList(), cancellationToken), reader.People, cancellationToken))
            .ToLookup(n => n.BillNumber, StringComparer.OrdinalIgnoreCase);
        NewsItem Marked(NewsItem n) => n with { Unseen = NewsSeenRules.IsUnseen(n.Codes, seen.Keys.ToHashSet()), New = IsNew(n) };
        return new NewsPage(shown.Select(b => b with { Items = told[b.BillNumber].Select(Marked).ToList() }).ToList(), more, reader.FollowsAnything)
        {
            OfMp = reader.Mp is not null, Initiated = reader.Initiated, AnyNew = ordered.Any(IsNew), OnlyNew = onlyNew, Visit = visit,
        };
    }

    public async Task<IReadOnlyList<UnseenText>> UnseenTextsOnAsync(Guid userId, string billNumber, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var news = await TextsAsync(await ReaderAsync(userId, cancellationToken), now - FeedRules.Period, now, cancellationToken);
        var seen = (await seenNews.OfMemberAsync(userId, cancellationToken)).Keys.ToHashSet();
        return news.Where(n => string.Equals(n.BillNumber, billNumber.Trim(), StringComparison.OrdinalIgnoreCase) && NewsSeenRules.IsUnseen(n.Codes, seen))
            .DistinctBy(n => n.Target).Select(n => new UnseenText(n.Target.TextId, n.Codes)).ToList();
    }

    public async Task<SeenTexts> SeenTextsAsync(Guid userId, CancellationToken cancellationToken) => new(await seenNews.OfMemberAsync(userId, cancellationToken));

    public Task SeenAsync(Guid userId, IReadOnlyCollection<Guid> codes, CancellationToken cancellationToken) => seenNews.KeepAsync(userId, codes, cancellationToken);

    /// <summary>Whom the news are for: what they follow, and the MP they speak for with what that MP made.</summary>
    private sealed record Reader(Guid UserId, ILookup<string, string> Follows, long? Mp, HashSet<string> Initiated, List<(Guid ProposalId, string BillNumber)> Made)
    {
        public bool FollowsAnything => Follows.Count > 0;

        /// <summary>The MP's own bills are told of as followed ones are, without following them.</summary>
        public List<string> Numbers { get; } = Follows[FollowKinds.Bill].Union(Initiated, StringComparer.OrdinalIgnoreCase).ToList();

        public HashSet<long> People { get; } = Follows[FollowKinds.Mp].Select(k => long.Parse(k, CultureInfo.InvariantCulture)).ToHashSet();
    }

    private async Task<Reader> ReaderAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var follows = await db.Follows.AsNoTracking().Where(f => f.UserId == userId).Select(f => new { f.Kind, f.Key }).ToListAsync(ct);
        var mp = (await links.SpeaksForAsync([userId], ct)).TryGetValue(userId, out var spokenFor) ? spokenFor : (long?)null;
        var initiated = (mp is { } id ? await initiators.BillsOfAsync(id, ct) : []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var made = mp is { } speaking ? (await proposals.OfMpAsync(speaking, ct)).Select(p => (p.ProposalId, p.BillNumber)).ToList() : [];
        return new Reader(userId, follows.ToLookup(f => f.Kind, f => f.Key), mp, initiated, made);
    }

    /// <summary>The texts that are news to the reader, one in as many ways as it is (<see cref="FeedRules.Once"/>).</summary>
    private async Task<List<NewsItem>> TextsAsync(Reader reader, DateTimeOffset since, DateTimeOffset now, CancellationToken ct)
    {
        var news = (await ResponsesAsync(reader.Mp, reader.Numbers, reader.People, since, now, ct)).ToList();
        news.AddRange(await StatementsAsync(reader.Follows[FollowKinds.Organisation].ToList(), reader.Initiated, since, ct));
        news.AddRange(await MembersAsync(reader.UserId, reader.Follows[FollowKinds.Member].ToList(), since, ct));
        news.AddRange((await comments.UnderArgumentsOfAsync(reader.UserId, since, ct))
            .Select(c => new NewsItem(NewsKinds.Commented, c.At, c.BillNumber, NewsTarget.Of(NewsTargets.Comment, c.CommentId))));
        news.AddRange(await MentionsAsync(reader.UserId, since, ct));
        if (reader.Mp is { } speaking)
        {
            news.AddRange(await ToMpAsync(speaking, reader.UserId, reader.Made.Select(p => p.ProposalId).ToList(), since, ct));
        }

        return news;
    }

    /// <summary>What the Seimas and its committees did with the followed bills, and the proposals registered to change them.</summary>
    private async Task<List<NewsItem>> OfBillsAsync(List<string> numbers, DateTimeOffset since, DateTimeOffset now, CancellationToken ct)
    {
        var today = VilniusTime.DateOf(now);
        var followed = numbers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var news = (await bills.StageResultsAsync(numbers, since, ct))
            .Select(v => new NewsItem(NewsKinds.Voted, v.HeldAt, v.BillNumber, new NewsTarget(NewsTargets.Vote, FollowRules.VotedKey(v.VoteId))) { Vote = v, Codes = [NewsCodes.Of(BillEventKinds.Voted, v.BillNumber, FollowRules.VotedKey(v.VoteId))] })
            .ToList();
        news.AddRange((await agenda.ForBillsAsync(numbers, ct)).Values
            .Where(p => p.Since is not null && p.Date >= today)
            .Select(p => new NewsItem(NewsKinds.Planned, p.Since!.Value, p.BillNumber, NewsTarget.Bill(p.BillNumber)) { Planned = p, Codes = [NewsCodes.Of(BillEventKinds.Planned, p.BillNumber, FollowRules.PlannedKey(p.Date))] }));
        news.AddRange((await committees.NextForBillsAsync(numbers, today, ct)).Values
            .Select(c => new NewsItem(NewsKinds.Committee, c.Since, c.BillNumber, NewsTarget.Bill(c.BillNumber)) { Committee = c, Codes = [NewsCodes.Of(BillEventKinds.Committee, c.BillNumber, FollowRules.CommitteeKey(c.Committee, c.Day))] }));
        news.AddRange((await closures.ClosedAsync(since, now.AddSeconds(1), ct))
            .Where(c => followed.Contains(c.BillNumber))
            .Select(c => new NewsItem(NewsKinds.Closed, c.ClosedAt, c.BillNumber, NewsTarget.Bill(c.BillNumber)) { Closure = c, Codes = [NewsCodes.Of(BillEventKinds.Closed, c.BillNumber, FollowRules.ClosedKey(c.ClosedAt))] }));
        news.AddRange((await proposals.ListedSinceAsync(since, ct))
            .Where(p => followed.Contains(p.BillNumber) && FollowRules.ProposalIsNews(p.RegisteredOn, p.ListedAt))
            .GroupBy(p => (p.BillNumber, Day: VilniusTime.DateOf(p.ListedAt)))
            .Select(g => new NewsItem(NewsKinds.Proposals, g.Max(p => p.ListedAt), g.Key.BillNumber, NewsTarget.Bill(g.Key.BillNumber)) 
            {
                Count = g.Count(),
                Codes = g.Select(p => NewsCodes.Of(BillEventKinds.NewProposals, p.BillNumber, FollowRules.ProposalsKey(p.ListedAt))).Distinct().ToList(),
                // Named for the news shown (WithProposalsAsync).
                Proposals = g.Select(p => new NamedProposal(p.Id, "", false)).ToList(),
            }));
        return news;
    }

    /// <summary>The titles of the registered proposals, the first few of each piece of news that have one.</summary>
    private async Task<List<NewsItem>> WithProposalsAsync(List<NewsItem> shown, CancellationToken ct)
    {
        var ids = shown.SelectMany(n => n.Proposals).Select(p => p.Id).ToList();
        if (ids.Count == 0)
        {
            return shown;
        }

        var facts = (await proposals.OfIdsAsync(ids, ct)).ToDictionary(p => p.Id);
        return shown.Select(n => n.Proposals.Count == 0 ? n : n with
        {
            Proposals = n.Proposals.Select(p => facts.GetValueOrDefault(p.Id)).Where(p => p?.Title is not null).Take(FeedRules.ProposalsNamed)
                .Select(p => new NamedProposal(p!.Id, p.Title!, p.Source == DescriptionSources.Ai)).ToList(),
        }).ToList();
    }

    /// <summary>MPs' answers on the followed bills, and the followed MPs' on any; never those of the MP the person speaks for.</summary>
    private async Task<IEnumerable<NewsItem>> ResponsesAsync(
        long? own, List<string> numbers, HashSet<long> followed, DateTimeOffset since, DateTimeOffset now, CancellationToken ct)
    {
        if (numbers.Count == 0 && followed.Count == 0)
        {
            return [];
        }

        var onBills = numbers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (await responses.AnnouncedAsync(since, now.AddSeconds(1), ct))
            .Where(r => r.SeimasPersonId != own && (onBills.Contains(r.BillNumber) || followed.Contains(r.SeimasPersonId)))
            .Select(r => new NewsItem(NewsKinds.Response, r.AnnouncedAt, r.BillNumber, NewsTarget.Of(NewsTargets.Response, r.Id))
            {
                SeimasPersonId = r.SeimasPersonId,
                // As the emails know it, and as the bill's page does.
                Codes = [NewsCodes.Of(BillEventKinds.Response, r.BillNumber, FollowRules.ResponseKey(r.SeimasPersonId, r.AnnouncedAt)), NewsCodes.Text(r.Id)],
            });
    }

    /// <summary>The positions of the followed organisations, and every organisation's on the bills the MP initiated.</summary>
    private async Task<IEnumerable<NewsItem>> StatementsAsync(List<string> keys, HashSet<string> initiated, DateTimeOffset since, CancellationToken ct)
    {
        var ids = keys.Select(k => Guid.TryParse(k, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToList();
        var published = (await organisations.PublicStatementsAsync(ids, since, ct)).Concat(await organisations.PublicStatementsOnAsync(initiated, since, ct)).DistinctBy(s => s.Id).ToList();
        if (published.Count == 0)
        {
            return [];
        }

        var known = await organisations.FindManyAsync(published.Select(s => s.OrganisationId).Distinct().ToList(), ct);
        return published
            .Where(s => known.ContainsKey(s.OrganisationId))
            .Select(s => new NewsItem(NewsKinds.Statement, s.FirstPublicAt, s.BillNumber, NewsTarget.Of(NewsTargets.Statement, s.Id)) { Organisation = known[s.OrganisationId] });
    }

    private async Task<IEnumerable<NewsItem>> MembersAsync(Guid userId, List<string> profileIds, DateTimeOffset since, CancellationToken ct)
    {
        if (profileIds.Count == 0)
        {
            return [];
        }

        var shown = (await profiles.PublicByIdsAsync(profileIds, ct)).Values.Where(p => p.UserId != userId).ToDictionary(p => p.UserId);
        return (await texts.PublishedSinceAsync(shown.Keys.ToList(), since, ct)).Select(t =>
        {
            var argument = t.Kind == MemberTextKinds.Argument;
            var author = shown[t.AuthorUserId];
            return new NewsItem(argument ? NewsKinds.Argument : NewsKinds.Comment, t.PublishedAt, t.BillNumber, NewsTarget.Of(argument ? NewsTargets.Reason : NewsTargets.Comment, t.Id))
            {
                Member = new FollowedMember(author.ProfileId, author.DisplayName) { NameConfirmed = author.NameConfirmed },
            };
        });
    }

    /// <summary>The texts that mention the member by their public profile (design 8.36), while others may; the profile says itself who that is.</summary>
    private async Task<IEnumerable<NewsItem>> MentionsAsync(Guid userId, DateTimeOffset since, CancellationToken ct) =>
        (await profiles.ForAccountsAsync([userId], ct)).GetValueOrDefault(userId) is { Mentionable: true } own
            ? (await memberTags.OfProfileAsync(own.ProfileId, since, ct))
                .Select(t => new NewsItem(NewsKinds.Mentioned, t.PublishedAt, t.BillNumber, NewsTarget.Of(t.Kind == MemberTextKinds.Comment ? NewsTargets.Comment : NewsTargets.Reason, t.TextId)))
            : [];

    /// <summary>The comments under the MP's answers, and the texts that mention the MP or name the MP's proposals.</summary>
    private async Task<IEnumerable<NewsItem>> ToMpAsync(long mp, Guid userId, List<Guid> made, DateTimeOffset since, CancellationToken ct)
    {
        static NewsItem Of(string kind, MpTextFacts text) => new(
            kind, text.PublishedAt, text.BillNumber, NewsTarget.Of(text.Kind == MemberTextKinds.Argument ? NewsTargets.Reason : NewsTargets.Comment, text.Id))
        {
            // Named for the news shown (WithProposalsAsync).
            Proposals = text.ProposalIds.Select(p => new NamedProposal(p, "", false)).ToList(),
        };
        // An office member may mention their own MP; that is not news to them.
        var own = (await texts.PublishedSinceAsync([userId], since, ct)).Select(t => t.Id).ToHashSet();
        return (await mpTexts.UnderAnswersAsync(mp, userId, since, ct)).Select(t => Of(NewsKinds.AnswerCommented, t with { ProposalIds = [] }))
            .Concat((await mpTexts.NamingProposalsAsync(made, mp, userId, since, ct)).Select(t => Of(NewsKinds.ProposalNamed, t)))
            .Concat((await tags.OfMpAsync(mp, since, ct)).Where(t => !own.Contains(t.TextId)).Select(t => Of(NewsKinds.MpMentioned, new MpTextFacts(t.TextId, t.Kind, t.BillNumber, t.PublishedAt))));
    }

    /// <summary>What became of the proposals the person supports, or the MP made (design 8.33.8); how a followed bill itself ended is its own news.</summary>
    private async Task<IEnumerable<NewsItem>> BecameAsync(
        string kind, List<(Guid ProposalId, string BillNumber)> supported, List<string> followed, DateTimeOffset since, DateTimeOffset now, CancellationToken ct)
    {
        if (supported.Count == 0)
        {
            return [];
        }

        var numbers = supported.Select(s => s.BillNumber).Distinct().ToList();
        var votes = (await bills.StageResultsAsync(numbers, since, ct)).ToLookup(v => v.BillNumber, StringComparer.OrdinalIgnoreCase);
        var closed = (await closures.ClosedAsync(since, now.AddSeconds(1), ct)).ToLookup(c => c.BillNumber, StringComparer.OrdinalIgnoreCase);
        var own = followed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (await proposals.OfIdsAsync(supported.Select(s => s.ProposalId).ToList(), ct)).SelectMany(p =>
            ProposalNewsRules.Of(p, votes[p.BillNumber].LastOrDefault(v => v.Stage == BillStages.Adoption), closed[p.BillNumber].LastOrDefault())
                .Where(n => !(own.Contains(p.BillNumber) && ProposalNewsRules.IsEnd(n.Line.Kind)))
                .Select(n => new NewsItem(kind, n.At, p.BillNumber, NewsTarget.Of(NewsTargets.Proposal, p.Id))
                {
                    Codes = [NewsCodes.Of(BillEventKinds.Proposal, p.BillNumber, n.Key)],
                    Proposal = new ProposalNewsOf(p.Title!, p.Source == DescriptionSources.Ai, n.Line),
                }));
    }

    /// <summary>The names of the MPs in the news shown, and how the followed ones voted.</summary>
    private async Task<IReadOnlyList<NewsItem>> WithPeopleAsync(List<NewsItem> shown, HashSet<long> followed, CancellationToken ct)
    {
        var answering = shown.Where(n => n.SeimasPersonId is not null).Select(n => n.SeimasPersonId!.Value).ToHashSet();
        var voted = shown.Where(n => n.Vote is { HasResult: true, IsConsensus: false }).Select(n => n.Vote!.VoteId).Distinct().ToList();
        // None of the followed MPs may have a ballot in a vote: they did not take part, as the vote's email says (design 8.11.2).
        var ballots = voted.Count == 0 || followed.Count == 0
            ? new Dictionary<long, IReadOnlyDictionary<long, string>>()
            : await bills.ChoicesAsync(voted, followed, ct);
        var asked = answering.Concat(voted.Count == 0 ? [] : followed).Distinct().ToList();
        if (asked.Count == 0)
        {
            return shown;
        }

        var people = await mps.MpsAsync(asked, ct);
        var factions = answering.Count == 0 ? new Dictionary<long, string>() : await mps.FactionsAsync(answering, ct);
        return shown.Select(n => n switch
        {
            { SeimasPersonId: { } id } => n with { Mp = people.GetValueOrDefault(id), Faction = factions.GetValueOrDefault(id) },
            { Vote: { HasResult: true, IsConsensus: false } vote } => n with
            {
                Mps = followed.Where(people.ContainsKey)
                    .Select(id => new MpBallot(people[id], ballots.GetValueOrDefault(vote.VoteId)?.GetValueOrDefault(id) ?? BallotChoices.DidNotVote))
                    .OrderBy(b => b.Mp.LastName, LithuanianOrder).ThenBy(b => b.Mp.FirstName, LithuanianOrder).ToList(),
            },
            _ => n,
        }).ToList();
    }
}

/// <summary>Design 8.35.1 as pure functions.</summary>
internal static class FeedRules
{
    /// <summary>How far back the news reach.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromDays(30);

    /// <summary>How many of a bill's registered proposals one piece of news names; the rest are on the bill's page.</summary>
    public const int ProposalsNamed = 3;

    /// <summary>
    /// A text that is news in two ways is told once, in the way that says most to the reader: that it stands under their own argument or
    /// answer, then that it mentions them, then that it names their proposal, then that somebody they follow wrote it. The proposals it names stay with it.
    /// </summary>
    public static IEnumerable<NewsItem> Once(IReadOnlyCollection<NewsItem> news)
    {
        var told = news.Where(IsText).GroupBy(n => n.Target).ToDictionary(
            g => g.Key,
            g => (g.MinBy(n => Telling.IndexOf(n.Kind))!.Kind, Proposals: g.Select(n => n.Proposals).FirstOrDefault(p => p.Count > 0)));
        return news.Where(n => !IsText(n) || told[n.Target].Kind == n.Kind)
            .Select(n => IsText(n) && told[n.Target].Proposals is { } named ? n with { Proposals = named } : n);
    }

    private static readonly List<string> Telling = [NewsKinds.Commented, NewsKinds.AnswerCommented, NewsKinds.Mentioned, NewsKinds.MpMentioned, NewsKinds.ProposalNamed, NewsKinds.Argument, NewsKinds.Comment];

    private static bool IsText(NewsItem news) => Telling.Contains(news.Kind);

    /// <summary>The news of the period, the newest first, in an order that stays the same from one reading to the next.</summary>
    public static IReadOnlyList<NewsItem> Ordered(IEnumerable<NewsItem> news, DateTimeOffset since, DateTimeOffset now) =>
        news.Where(n => n.At >= since && n.At <= now)
            .OrderByDescending(n => n.At)
            .ThenBy(n => n.Kind, StringComparer.Ordinal)
            .ThenBy(n => n.BillNumber, StringComparer.Ordinal)
            .ThenBy(n => n.Target.Id, StringComparer.Ordinal)
            .ToList();
}
