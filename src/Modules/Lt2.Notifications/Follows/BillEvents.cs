using Lt2.SharedKernel;

namespace Lt2.Notifications.Follows;

/// <summary>
/// What happened on bills, for the followed ones, those with a followed tag and for the active ones under them (design 8.35.1), read afresh from the same sources as the follow
/// emails. The same for everyone.
/// </summary>
internal sealed class BillEvents(
    IBillCatalogue bills, IPlannedAgenda agenda, ICommitteeAgenda committees, IRecordClosureFeed closures, IBillProposals proposals, IMpResponseFeed responses)
{
    /// <summary>What the Seimas and its committees did with the given bills, and the proposals registered to change them.</summary>
    public async Task<List<NewsItem>> OfBillsAsync(List<string> numbers, DateTimeOffset since, DateTimeOffset now, CancellationToken ct)
    {
        var today = VilniusTime.DateOf(now);
        var given = numbers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var news = (await bills.StageResultsAsync(numbers, since, ct))
            .Select(v => new NewsItem(NewsKinds.Voted, v.HeldAt, v.BillNumber, new NewsTarget(NewsTargets.Vote, FollowRules.VotedKey(v.VoteId))) { Vote = v, Codes = [NewsCodes.Of(BillEventKinds.Voted, v.BillNumber, FollowRules.VotedKey(v.VoteId))] })
            .ToList();
        news.AddRange((await agenda.ForBillsAsync(numbers, ct)).Values
            .Where(p => p.Since is not null && p.Date >= today)
            .Select(p => new NewsItem(NewsKinds.Planned, p.Since!.Value, p.BillNumber, NewsTarget.Bill(p.BillNumber)) { Planned = p, Codes = [NewsCodes.Of(BillEventKinds.Planned, p.BillNumber, FollowRules.PlannedKey(p.Date))] }));
        news.AddRange((await committees.NextForBillsAsync(numbers, today, ct)).Values
            .Select(c => new NewsItem(NewsKinds.Committee, c.Since, c.BillNumber, NewsTarget.Bill(c.BillNumber)) { Committee = c, Codes = [NewsCodes.Of(BillEventKinds.Committee, c.BillNumber, FollowRules.CommitteeKey(c.Committee, c.Day))] }));
        news.AddRange((await closures.ClosedAsync(since, now.AddSeconds(1), ct))
            .Where(c => given.Contains(c.BillNumber))
            .Select(c => new NewsItem(NewsKinds.Closed, c.ClosedAt, c.BillNumber, NewsTarget.Bill(c.BillNumber)) { Closure = c, Codes = [NewsCodes.Of(BillEventKinds.Closed, c.BillNumber, FollowRules.ClosedKey(c.ClosedAt))] }));
        news.AddRange((await proposals.ListedSinceAsync(since, ct))
            .Where(p => given.Contains(p.BillNumber) && FollowRules.ProposalIsNews(p.RegisteredOn, p.ListedAt))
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

    /// <summary>
    /// For the bills with a followed tag (design 8.11.9), which may be a hundred: that they were registered, and what the Seimas and its committees did with
    /// them; not the proposals and texts on them, which are for who follows the bill.
    /// </summary>
    public async Task<List<NewsItem>> OfTaggedAsync(List<string> numbers, DateTimeOffset since, DateTimeOffset now, CancellationToken ct)
    {
        var given = numbers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var news = (await OfBillsAsync(numbers, since, now, ct)).Where(n => n.Kind != NewsKinds.Proposals).ToList();
        news.AddRange((await bills.RegisteredSinceAsync(VilniusTime.DateOf(since), ct))
            .Where(b => given.Contains(b.Key))
            .Select(b => new NewsItem(NewsKinds.Registered, VilniusTime.StartOf(b.Value), b.Key, NewsTarget.Bill(b.Key)) { Codes = [NewsCodes.Of(BillEventKinds.Registered, b.Key, FollowRules.RegisteredKey(b.Value))] }));
        return news;
    }

    /// <summary>MPs' answers on the followed bills, and the followed MPs' on any; never those of the MP the person speaks for.</summary>
    public async Task<IEnumerable<NewsItem>> ResponsesAsync(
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
}
