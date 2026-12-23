using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;
using Lt2.Appeals;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>A proposal with how many support it, as the lists order them.</summary>
internal sealed record SupportedProposal(ProposalFacts Facts, ProposalSupportCount Support);

/// <summary>A bill of the list of proposals, before a page of them is read: its described open proposals in the bill page's order.</summary>
internal sealed record ProposalBill(string Number, DateOnly? Planned, IReadOnlyList<SupportedProposal> Proposals)
{
    public DateOnly Newest { get; } = Proposals.Max(p => p.Facts.RegisteredOn);

    public int MostSupport { get; } = Proposals.Max(p => p.Support.Supporters);
}

/// <summary>The orders of proposals (design 8.33.1, 8.33.4): the same input always gives the same order.</summary>
internal static class ProposalOrder
{
    /// <summary>Those still considered: the most supported first, then the newest.</summary>
    public static IReadOnlyList<SupportedProposal> Open(IEnumerable<SupportedProposal> proposals) =>
        proposals.OrderByDescending(p => p.Support.Supporters).ThenByDescending(p => p.Facts.RegisteredOn).ThenBy(p => p.Facts.Id).ToList();

    /// <summary>Those already decided: the newest first.</summary>
    public static IReadOnlyList<SupportedProposal> Decided(IEnumerable<SupportedProposal> proposals) =>
        proposals.OrderByDescending(p => p.Facts.RegisteredOn).ThenBy(p => p.Facts.Id).ToList();

    /// <summary>
    /// The bills by <paramref name="sort"/> (<see cref="ProposalSorts"/>; anything else is the first): the soonest planned date,
    /// then the newest proposal; or the most supported proposal; or the newest one.
    /// </summary>
    public static IReadOnlyList<ProposalBill> Bills(IEnumerable<ProposalBill> bills, string? sort)
    {
        var ordered = sort switch
        {
            ProposalSorts.Supported => bills.OrderByDescending(b => b.MostSupport).ThenByDescending(b => b.Newest),
            ProposalSorts.Newest => bills.OrderByDescending(b => b.Newest),
            _ => bills.OrderBy(b => b.Planned ?? DateOnly.MaxValue).ThenByDescending(b => b.Newest),
        };
        return ordered.ThenBy(b => b.Number, StringComparer.Ordinal).ToList();
    }
}

/// <summary>
/// The handler of the proposals' reads (design 8.33), composed by the host: the Parliament module's proposals, whether each is
/// still open and its description, and the Appeals module's support. Called by the endpoints (<c>ProposalEndpoints</c>) and the
/// server-rendered pages (<see cref="ServerParliamentApi"/>, <see cref="ServerProposalsApi"/>).
/// </summary>
internal sealed class ProposalReads(
    IBillProposals proposals, IParliamentQueries queries, IProposalSupports supports, IBillCatalogue bills, IPlannedAgenda agenda, IAppealsModule appeals,
    IProposalMentions mentions, IMpDirectory mps, RecordOfRequest record, IHttpContextAccessor accessor)
{
    private static readonly Error NotFound = Error.NotFound("not-found");

    /// <summary>
    /// A bill's proposals (design 8.33.1); the limit as <see cref="ProposalLimits"/> reads it. When the record is closed, what was
    /// still considered is decided too: a bill rejected or withdrawn without a vote the open data shows. The one
    /// <paramref name="asked"/> for (a link to it, design 8.33.7) is among those answered, on the list's own pages, with all the
    /// texts that name it; one the bill does not have changes nothing.
    /// </summary>
    public async Task<Result<BillProposalsResponse>> OfBillAsync(string number, int? limit, Guid? asked, CancellationToken ct)
    {
        if (await bills.FindAsync(number, ct) is not { } bill)
        {
            return NotFound;
        }

        var facts = await proposals.OfBillsAsync([bill.Number], ct);
        if (facts.Count == 0)
        {
            return new BillProposalsResponse([], 0);
        }

        var counted = await SupportedAsync(facts, ct);
        var closed = facts.Any(f => f.Open) && await record.GetAsync(bill.Number, ct) is { IsSuccess: true, Value.Status: BillRecordStatuses.Closed };
        var open = ProposalOrder.Open(counted.Where(p => p.Facts.Open && !closed));
        var decided = ProposalOrder.Decided(counted.Where(p => !p.Facts.Open || closed));
        var place = Math.Max(Place(open, asked), Place(decided, asked));
        var shown = ProposalLimits.Of(limit);
        if (place > shown)
        {
            shown = Math.Min(ListPaging.Through(place, ProposalLimits.First, ListPaging.RowStep), ProposalLimits.Max);
        }

        var (openShown, decidedShown) = (open.Take(shown).ToList(), decided.Take(shown).ToList());
        var infos = await queries.ProposalsAsync(openShown.Concat(decidedShown).Select(p => p.Facts.Id).ToList(), ct);
        var named = await MentionsAsync(infos.Keys, place > 0 ? asked : null, ct);
        return new BillProposalsResponse(Responses(openShown, infos, named), open.Count)
        {
            Decided = Responses(decidedShown, infos, named),
            DecidedTotal = decided.Count,
            Described = facts.Count(f => f.Described),
            Support = open.Sum(p => p.Support.Supporters),
            For = SideProposalRules.Top(open.Select(p => (p.Facts, p.Support.For))).ToResponse(),
            Against = SideProposalRules.Top(open.Select(p => (p.Facts, p.Support.Against))).ToResponse(),
        };
    }

    /// <summary>
    /// The bills with described proposals still considered (design 8.33.4); a bill whose record is closed or hidden has none to
    /// support, so it is not listed. With a <paramref name="query"/>, only the proposals it finds, and every number is of them.
    /// </summary>
    public async Task<Result<ProposalBillsResponse>> BillsAsync(string? query, string? sort, bool broadInterest, int limit, string? cursor, CancellationToken ct)
    {
        var open = await proposals.OpenDescribedAsync(ct);
        var numbers = open.Select(p => p.BillNumber).Distinct().ToList();
        var states = numbers.Count == 0 ? new Dictionary<string, BillRecordState>() : await appeals.BillStatesAsync(numbers, ct);
        var described = await SupportedAsync(await FoundAsync(open, numbers, states, SearchText.Words(query), ct), ct);
        var byBill = described.GroupBy(p => p.Facts.BillNumber).ToDictionary(g => g.Key, ProposalOrder.Open);
        var planned = numbers.Count == 0 ? new Dictionary<string, PlannedDate>() : await agenda.ForBillsAsync(numbers, ct);
        var all = byBill.Where(b => states.GetValueOrDefault(b.Key) is { Status: BillRecordStatuses.Open })
            .Select(b => new ProposalBill(b.Key, planned.GetValueOrDefault(b.Key)?.Date, b.Value)).ToList();
        var marked = all.Where(b => states[b.Number].BroadInterest).ToList();
        var kept = broadInterest ? marked : all;

        var offset = VoteListQuery.Number(cursor) ?? 0;
        var page = ProposalOrder.Bills(kept, sort).Skip(offset).Take(limit).ToList();
        var pageNumbers = page.Select(b => b.Number).ToList();
        var titles = pageNumbers.Count == 0 ? new Dictionary<string, BillFacts>() : await bills.FindManyAsync(pageNumbers, ct);
        var openOf = (await proposals.OfBillsAsync(pageNumbers, ct)).Where(f => f.Open).GroupBy(f => f.BillNumber).ToDictionary(g => g.Key, g => g.Count());
        var infos = await queries.ProposalsAsync(page.SelectMany(b => b.Proposals.Take(ProposalLimits.PerBill)).Select(p => p.Facts.Id).ToList(), ct);
        var named = await MentionsAsync(infos.Keys, null, ct);
        return new ProposalBillsResponse(
            page.Select(b => new ProposalBillResponse(
                new BillLink(b.Number, titles.GetValueOrDefault(b.Number)?.Title ?? b.Number, states[b.Number].PlainTitle),
                AppealMapping.Map(planned.GetValueOrDefault(b.Number)),
                states[b.Number].BroadInterest,
                Responses(b.Proposals.Take(ProposalLimits.PerBill), infos, named),
                openOf.GetValueOrDefault(b.Number))).ToList(),
            kept.Count,
            offset + page.Count < kept.Count ? (offset + page.Count).ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            all.Count,
            marked.Count);
    }

    /// <summary>
    /// The proposals <paramref name="words"/> find (design 8.33.4): every word is in the bill's number or titles, or in the
    /// proposal's own title, text or makers, as the search of bills folds them (<see cref="SearchText"/>). All of them for no words.
    /// </summary>
    private async Task<IReadOnlyList<ProposalFacts>> FoundAsync(
        IReadOnlyList<ProposalFacts> open, IReadOnlyCollection<string> numbers, IReadOnlyDictionary<string, BillRecordState> states, IReadOnlyList<string> words, CancellationToken ct)
    {
        if (words.Count == 0 || open.Count == 0)
        {
            return open;
        }

        var titles = await bills.FindManyAsync(numbers, ct);
        var makers = await proposals.MakersAsync(open.Select(p => p.Id).ToList(), ct);
        var ofBill = numbers.ToDictionary(n => n, n => SearchText.Fold($"{n} {titles.GetValueOrDefault(n)?.Title} {states.GetValueOrDefault(n)?.PlainTitle}"));
        var folded = words.Select(SearchText.Fold).ToList();
        return open.Where(p =>
        {
            var by = makers.GetValueOrDefault(p.Id);
            var own = SearchText.Fold($"{p.Title} {p.Text} {string.Join(' ', by?.Names ?? [])} {by?.Institution}");
            return folded.TrueForAll(w => ofBill[p.BillNumber].Contains(w, StringComparison.Ordinal) || own.Contains(w, StringComparison.Ordinal));
        }).ToList();
    }

    /// <summary>The caller's own support (design 8.33.2): <c>auth.required</c> for a visitor, <c>forbidden</c> without a member's session.</summary>
    public async Task<Result<MyProposalsResponse>> MineAsync(CancellationToken ct)
    {
        if (accessor.HttpContext?.User.UserId() is not { } userId)
        {
            return Error.Unauthorized("auth.required");
        }

        if (!await ServerStaff.IsAllowedAsync(accessor, Policies.Member))
        {
            return Error.Forbidden("forbidden");
        }

        var mine = await supports.MineAsync(userId, ct);
        return new MyProposalsResponse(mine.Proposals, mine.HasPositionConsent);
    }

    private async Task<IReadOnlyList<SupportedProposal>> SupportedAsync(IReadOnlyList<ProposalFacts> facts, CancellationToken ct)
    {
        // Only a described proposal can have support, and one whose description a moderator removed keeps it.
        var counts = await supports.CountsAsync(facts.Select(f => f.Id).ToList(), ct);
        return facts.Select(f => new SupportedProposal(f, counts.GetValueOrDefault(f.Id) ?? ProposalSupportCount.None)).ToList();
    }

    /// <summary>The place of the proposal in a list, from 1; 0 for none.</summary>
    private static int Place(IReadOnlyList<SupportedProposal> proposals, Guid? id) =>
        id is null ? 0 : proposals.Select((p, i) => p.Facts.Id == id ? i + 1 : 0).FirstOrDefault(n => n > 0);

    /// <summary>The texts that name the given proposals (design 8.33.7): the newest few of each, and all of the one <paramref name="whole"/> names.</summary>
    private async Task<Dictionary<Guid, ProposalMentionsResponse>> MentionsAsync(IEnumerable<Guid> ids, Guid? whole, CancellationToken ct)
    {
        var found = new Dictionary<Guid, ProposalMentions>(await mentions.OfAsync(ids.ToList(), ProposalLimits.Mentions, ct));
        if (whole is { } one && found.TryGetValue(one, out var few) && few.Reasons + few.Comments > few.Latest.Count
            && (await mentions.OfAsync([one], ProposalLimits.AllMentions, ct)).TryGetValue(one, out var all))
        {
            found[one] = all;
        }

        var people = found.Values.SelectMany(m => m.Latest).Select(m => m.Author.SeimasPersonId).OfType<long>().Distinct().ToList();
        var names = people.Count == 0 ? new Dictionary<long, MpFacts>() : await mps.MpsAsync(people, ct);
        return found.ToDictionary(m => m.Key, m => new ProposalMentionsResponse(
            m.Value.Reasons, m.Value.Comments,
            m.Value.Latest.Select(t => new ProposalMentionResponse(t.Kind, t.Id, CommentReads.Map(t.Author, names), t.Excerpt, t.PublishedAt)).ToList()));
    }

    private static List<BillProposalResponse> Responses(
        IEnumerable<SupportedProposal> shown, IReadOnlyDictionary<Guid, ProposalInfo> infos, IReadOnlyDictionary<Guid, ProposalMentionsResponse> named) =>
        shown.Where(p => infos.ContainsKey(p.Facts.Id))
            .Select(p => infos[p.Facts.Id].ToResponse(p.Facts, p.Support) with { Mentions = named.GetValueOrDefault(p.Facts.Id) }).ToList();
}

/// <summary>Server-side <see cref="IProposalsApi"/> for the server-rendered pages: <see cref="ProposalReads"/>, in-process; every write is the browser's.</summary>
internal sealed class ServerProposalsApi(ProposalReads reads, ErrorMapper errors) : IProposalsApi
{
    public async Task<ApiResult<ProposalBillsResponse>> GetProposalsAsync(
        string? query = null, string? sort = null, bool broadInterest = false, int? limit = null, string? cursor = null, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BillsAsync(query, sort, broadInterest, BillListLimits.Of(limit), cursor, cancellationToken));

    public async Task<ApiResult<MyProposalsResponse>> GetMineAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MineAsync(cancellationToken));

    public Task<ApiResult<ProposalSupportResponse>> SupportAsync(string billNumber, Guid id, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IProposalsApi>();

    public Task<ApiResult<ProposalSupportResponse>> WithdrawAsync(string billNumber, Guid id, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IProposalsApi>();

    public Task<ApiResult> DescribeAsync(Guid id, ProposalDescriptionRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IProposalsApi>();

    public Task<ApiResult> RemoveDescriptionAsync(Guid id, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IProposalsApi>();

    public Task<ApiResult> DescribeByAiAsync(Guid id, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IProposalsApi>();

    public Task<ApiResult<BillConclusionsResponse>> LookUpConclusionsAsync(string billNumber, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IProposalsApi>();
}
