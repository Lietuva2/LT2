using System.Security.Cryptography;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Meta;
using Lt2.Api.Contracts.Parliament;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Microsoft.Extensions.Options;

namespace Lt2.Web.Services;

/// <summary>
/// The handler of the public parliament reads (design 7.4, 8.18), the one place each operation is written: the HTTP endpoints
/// (<c>Endpoints/Parliament</c>) and the server-rendered pages (<see cref="ServerParliamentApi"/>, <see cref="ServerMetaApi"/>)
/// both call it. It reads its parameters as the API does (a limit out of range is the default, a blank search none), maps the
/// module's answers to the contracts (<see cref="ParliamentMapping"/>), adds what other modules hold, and answers
/// <c>not-found</c> for what does not exist.
/// </summary>
internal sealed class ParliamentReads(IParliamentQueries queries, Lt2.Appeals.IBillCards billCards, Lt2.Appeals.IAppealsModule appeals, IPlannedAgenda agenda, IMpDirectory mps, Lt2.Identity.IPoliticians politicians, IFollowerCounts followers, Lt2.Identity.IInventedMembersNotice inventedMembers, ICommitteeReads committees, CommitteeRows committeeRows, FollowsOfRequest followsOfRequest, IBillProposals proposals, IBillCatalogue bills, IBillInitiators initiators, TimeProvider clock)
{
    public const string ImportSource = "seimas-open-data";

    /// <summary>A committee's page and the agenda's sheet show committee days from today to this many days ahead (design 8.32.4).</summary>
    public const int CommitteeDaysAhead = 14;

    /// <summary>A committee's page shows its latest this many conclusions (design 8.32.4).</summary>
    public const int CommitteeConclusionsShown = 20;
    private static readonly Error NotFound = Error.NotFound("not-found");

    public async Task<Result<TermResponse>> CurrentTermAsync(CancellationToken ct) =>
        await queries.CurrentTermAsync(ct) is { } term ? term.ToResponse() : NotFound;

    /// <summary>The MPs of the term (design 7.3); with <paramref name="mine"/> ("Tik mano"), only those the caller follows.</summary>
    public async Task<Result<MpListResponse>> MpsAsync(string? faction, string? committee, string? q, string? cursor, bool mine, CancellationToken ct)
    {
        IReadOnlySet<string>? slugs = null;
        if (mine)
        {
            var followed = await followsOfRequest.MpsAsync(ct);
            if (!followed.IsSuccess)
            {
                return followed.Error!;
            }

            slugs = followed.Value;
        }

        var page = await queries.MpsAsync(new MpFilter(Blank(faction), Blank(committee), Blank(q), cursor) { Slugs = slugs }, ct);
        return new MpListResponse(page.Items.Select(m => m.ToResponse()).ToList(), page.Total, page.NextCursor);
    }

    public async Task<Result<MpProfileResponse>> MpAsync(string slug, CancellationToken ct)
    {
        if (await queries.MpAsync(slug, ct) is not { } p)
        {
            return NotFound;
        }

        var words = await RowWordsAsync(p.RecentVotes.Select(v => v.Vote.ToResponse()), ct);

        // The MP's Seimas identifier, read once for the two other modules' parts (the profile's own read does not carry it).
        var seimasPersonId = (await mps.FindMpAsync(slug, ct))?.SeimasPersonId;
        return new MpProfileResponse(
                p.Mp.ToResponse(),
                p.Term.ToResponse(),
                p.Mandate.ToResponse(),
                p.Memberships.Select(m => m.ToResponse()).ToList(),
                p.Contacts.Select(c => c.ToResponse()).ToList(),
                p.Statistics?.ToResponse(),
                p.RecentVotes.Select(v => v.ToResponse() with { Vote = Worded(v.Vote, words) }).ToList(),
                await ManagedSinceAsync(seimasPersonId, ct),
                await FollowersAsync(seimasPersonId, ct));
    }

    /// <summary>What the rows of a list of votes say of their bills: the readable titles, which are marked "Aktualus" and their tags.</summary>
    private sealed record RowWords(IReadOnlyDictionary<string, string> Titles, IReadOnlySet<string> Marked, IReadOnlyDictionary<string, IReadOnlyList<string>> Tags);

    /// <summary>
    /// Design 8.13.1, 8.13.4, 8.13.5: the readable titles, the marks and the tags of the bills a list of votes names, each read once for the answer
    /// (open and closed records only).
    /// </summary>
    private async Task<RowWords> RowWordsAsync(IEnumerable<VoteLink> votes, CancellationToken ct)
    {
        var numbers = votes.Where(v => v.Bill is not null).Select(v => v.Bill!.Number).Distinct().ToList();
        return numbers.Count == 0
            ? new RowWords(new Dictionary<string, string>(), new HashSet<string>(), new Dictionary<string, IReadOnlyList<string>>())
            : new RowWords(await PlainTitlesAsync(numbers, ct), await appeals.BroadInterestBillsAsync(ct), await appeals.TagsAsync(numbers, ct));
    }

    private static VoteLink Worded(VoteLink v, RowWords words)
    {
        var titled = Titled(v, words.Titles);
        return titled.Bill is { } b ? titled with { Bill = b with { BroadInterest = words.Marked.Contains(b.Number), Tags = words.Tags.GetValueOrDefault(b.Number) } } : titled;
    }

    /// <summary>A row of a list by vote: a vote on several bills also says which of them are marked, as the row names only one.</summary>
    private static VoteLink Worded(VoteRef v, RowWords words)
    {
        var marked = v.Bills.Count > 1 ? v.Bills.Select(b => b.Number).Where(words.Marked.Contains).ToList() : [];
        return Worded(v.ToResponse(), words) with { MarkedBills = marked.Count > 0 ? marked : null };
    }

    private async Task<IReadOnlyDictionary<string, string>> PlainTitlesAsync(IEnumerable<string> bills, CancellationToken ct)
    {
        var numbers = bills.Distinct().ToList();
        return numbers.Count == 0
            ? new Dictionary<string, string>()
            : (await appeals.PlainTitlesAsync(numbers, ct)).ToDictionary(t => t.Key, t => t.Value.Title);
    }

    private static VoteLink Titled(VoteLink v, IReadOnlyDictionary<string, string> titles) =>
        v.Bill is { } b && titles.TryGetValue(b.Number, out var title) ? v with { Bill = b with { PlainTitle = title } } : v;

    private static VoteSummaryResponse Titled(VoteSummaryResponse v, IReadOnlyDictionary<string, string> titles) => v with { Vote = Titled(v.Vote, titles) };

    /// <summary>Design 8.11.2: how many follow the MP, from Notifications; a number only.</summary>
    private async Task<int> FollowersAsync(long? seimasPersonId, CancellationToken ct) =>
        seimasPersonId is { } id ? await followers.MpAsync(id, ct) : 0;

    /// <summary>Design 8.5.2: the one public trace of a link, composed from the Identity module (the host composes modules).</summary>
    private async Task<DateTimeOffset?> ManagedSinceAsync(long? seimasPersonId, CancellationToken ct) =>
        seimasPersonId is { } id && (await politicians.TakenOverAsync([id], ct)).TryGetValue(id, out var since)
            ? since
            : null;

    /// <summary>
    /// The MP's votes, newest first (design 7.3, 8.18); the search, kind, ballot and limit as <see cref="VoteListQuery"/> and
    /// <see cref="MpVoteLimits"/> read them (an unknown kind every vote, an unknown ballot every ballot, a limit out of range the default).
    /// </summary>
    /// <summary>The MP's votes (design 7.3, 8.18); with <paramref name="mine"/> ("Mano"), only on the bills the caller follows.</summary>
    public async Task<Result<MpVotesResponse>> MpVotesAsync(
        string slug, string? q, string? kind, string? choice, DateOnly? until, int? limit, string? cursor, string? committee, bool mine, bool broadInterest, CancellationToken ct)
    {
        var bills = await BillsOfAsync(q, committee, mine, ct);
        if (!bills.IsSuccess)
        {
            return bills.Error!;
        }

        var votesKind = MpVoteLimits.Kind(kind) switch
        {
            VoteListQuery.StageResults => VoteHistoryKind.StageResults,
            VoteListQuery.Adoptions => VoteHistoryKind.Adoptions,
            _ => VoteHistoryKind.All,
        };
        var filter = new MpVoteFilter(
            bills.Value, votesKind, until, MpVoteLimits.Choice(choice), cursor, MpVoteLimits.Of(limit), await appeals.BroadInterestBillsAsync(ct), broadInterest);
        if (await queries.MpVotesAsync(slug, filter, ct) is not { } page)
        {
            return NotFound;
        }

        var words = await RowWordsAsync(page.Items.Select(v => v.Vote.ToResponse()), ct);
        var c = page.Counts;
        return new MpVotesResponse(
            page.Items.Select(v => v.ToResponse() with { Vote = Worded(v.Vote, words) }).ToList(), page.Total,
            new MpVoteCounts(c.All, c.For, c.Against, c.Abstain, c.DidNotVote), page.NextCursor, page.Lists.All, page.Lists.Marked);
    }

    public async Task<Result<IReadOnlyList<BodyListItem>>> BodiesAsync(string kind, CancellationToken ct) =>
        Result<IReadOnlyList<BodyListItem>>.Success((await queries.BodiesAsync(kind, ct)).Select(b => b.ToResponse()).ToList());

    public async Task<Result<BodyResponse>> BodyAsync(string kind, string slug, CancellationToken ct)
    {
        if (await queries.BodyAsync(kind, slug, ct) is not { } b)
        {
            return NotFound;
        }

        var words = await RowWordsAsync(b.RecentVotes.Select(v => v.Vote.ToResponse()), ct);
        var response = new BodyResponse(
            b.Body.ToResponse(),
            b.Term.ToResponse(),
            b.Members.Select(m => m.ToResponse()).ToList(),
            b.RecentVotes.Select(v => v.ToResponse() with { Vote = Worded(v.Vote, words) }).ToList());
        if (kind != BodyKinds.Committee)
        {
            return response;
        }

        // Design 8.32.4: a committee's sittings from today to 14 days ahead with the bills entered for each, and its latest conclusions.
        var today = VilniusTime.Today(clock);
        return response with
        {
            Sittings = await committeeRows.MapAsync(await committees.DaysAsync(today, today.AddDays(CommitteeDaysAhead), slug, ct), ct),
            Conclusions = (await committees.ConclusionsAsync(slug, CommitteeConclusionsShown, ct)).Select(CommitteeEntryWrites.Map).ToList(),
        };
    }

    public async Task<Result<BillListResponse>> BillsAsync(string? q, string? cursor, CancellationToken ct)
    {
        var page = await queries.BillsAsync(await billCards.SearchAsync(Blank(q), ct), cursor, 50, ct);
        return new BillListResponse(page.Items.Select(b => b.ToResponse()).ToList(), page.Total, page.NextCursor);
    }

    public async Task<Result<BillResponse>> BillAsync(string number, CancellationToken ct)
    {
        if (await queries.BillAsync(number, ct) is not { } b)
        {
            return NotFound;
        }

        var planned = (await agenda.ForBillsAsync([b.Number], ct)).GetValueOrDefault(b.Number);

        // Design 8.4 (owner, 2026-11-16, 2026-11-25): an entered date's source is the day's agenda document, its row's address. A
        // moderator's date has none, nor has the approved agenda's: it comes from the open data, which has no page to show.
        var agendaPage = planned is { SetByModerator: false, Approved: false } ? planned.SourceUrl : null;
        var votes = b.Votes.Select(v => v.ToResponse()).ToList();
        var titles = await PlainTitlesAsync(votes.Select(v => v.Vote.Bill?.Number).Concat(b.Together.Select(t => t.Number)).OfType<string>(), ct);
        return new BillResponse(b.Number, b.Title, b.ESeimasUrl, votes.Select(v => Titled(v, titles)).ToList(), AppealMapping.Map(planned), agendaPage)
        {
            RegisteredOn = b.RegisteredOn,
            Initiators = b.Initiators.Select(i => new BillInitiatorResponse(i.Name, i.Mp?.ToResponse())).ToList(),
            Committee = CommitteeMapping.Map(await committees.BillAsync(b.Number, VilniusTime.Today(clock), ct)),
            Together = b.Together.Select(t => new BillLink(t.Number, t.Title, titles.GetValueOrDefault(t.Number))).ToList(),
            Act = b.Act is { } act
                ? new BillActResponse(act.Kind, act.Number, act.Title, act.AdoptedOn, act.PublishedOn, act.InForceOn, act.InForceNote, act.RepealedOn, act.TarCode, act.Url)
                : null,
            Debates = b.Debates is { } said ? new BillDebatesSummaryResponse(said.Debates, said.Summaries, said.LatestStage, said.LatestAt) : null,
        };
    }

    /// <summary>Design 8.36: the sitting MPs, those who initiated the bill first in the source's order, then the others by last name.</summary>
    public async Task<Result<BillMpsResponse>> BillMpsAsync(string number, CancellationToken ct)
    {
        if (await bills.FindAsync(number, ct) is not { } bill)
        {
            return NotFound;
        }

        var initiated = (await initiators.OfBillAsync(bill.Number, ct)).Select((id, place) => (id, place)).ToDictionary(i => i.id, i => i.place);
        var sitting = await mps.SittingMpsAsync(ct);
        var factions = await mps.FactionsAsync(sitting.Select(m => m.SeimasPersonId).ToList(), ct);
        return new BillMpsResponse(sitting
            .OrderBy(m => initiated.GetValueOrDefault(m.SeimasPersonId, int.MaxValue)) // stable: the others stay by last name
            .Select(m => new BillMpResponse(m.Slug, m.FirstName, m.LastName, factions.GetValueOrDefault(m.SeimasPersonId), initiated.ContainsKey(m.SeimasPersonId)))
            .ToList());
    }

    /// <summary>Design 8.29.5: the debates on the bill that have summaries, each with the vote it stands on, named as in the page's list of votes.</summary>
    public async Task<Result<BillDebatesResponse>> BillDebatesAsync(string number, CancellationToken ct)
    {
        if (await queries.BillDebatesAsync(number, ct) is not { } debates)
        {
            return NotFound;
        }

        return new BillDebatesResponse(debates.Select(d =>
        {
            var vote = d.Vote.ToResponse();
            return new BillDebateResponse(vote.Vote, Components.Parliament.VotePage.NameOnBill(vote, d.AgendaItemTitle), vote.Totals, d.Debate.ToResponse());
        }).ToList());
    }

    /// <summary>Design 7.3: the bills an MP made proposals to, latest first, with their readable titles; the limit as <see cref="ProposalLimits"/> reads it.</summary>
    public async Task<Result<MpProposalsResponse>> MpProposalsAsync(string slug, int? limit, CancellationToken ct)
    {
        if (await queries.MpProposalsAsync(slug, ProposalLimits.Of(limit), ct) is not { } page)
        {
            return NotFound;
        }

        var titles = await PlainTitlesAsync(page.Items.Select(i => i.Bill.Number), ct);
        return new MpProposalsResponse(
            page.Items.Select(i => new MpProposalBillResponse(
                new BillLink(i.Bill.Number, i.Bill.Title, titles.GetValueOrDefault(i.Bill.Number)), i.LatestOn, i.Count, i.Withdrawn, i.Joint)).ToList(),
            page.Total);
    }

    /// <summary>
    /// Design 8.18: the history of votes; the kind, the search and the limit are read as <see cref="VoteListQuery"/> reads them
    /// (an unknown kind the stage results, a limit out of range the default).
    /// </summary>
    /// <summary>
    /// The bills a list of votes keeps (design 8.18): the search's (null for every bill), those <paramref name="committee"/> leads
    /// as the main committee (8.32.4) and, with <paramref name="mine"/> ("Mano"), only those the caller follows; refused without a member's session.
    /// </summary>
    private async Task<Result<IReadOnlyCollection<string>?>> BillsOfAsync(string? q, string? committee, bool mine, CancellationToken ct)
    {
        var found = await billCards.SearchAsync(VoteListQuery.Query(q), ct);
        if (!string.IsNullOrWhiteSpace(committee))
        {
            found = FollowsOfRequest.Narrowed(found, await committees.LedByAsync(committee.Trim(), ct));
        }

        if (!mine)
        {
            return Result<IReadOnlyCollection<string>?>.Success(found);
        }

        var followed = await followsOfRequest.BillsAsync(ct);
        return followed.IsSuccess
            ? Result<IReadOnlyCollection<string>?>.Success(FollowsOfRequest.Narrowed(found, followed.Value))
            : followed.Error!;
    }

    /// <summary>The history of votes (design 8.18); with <paramref name="mine"/> ("Mano"), only on the bills the caller follows.</summary>
    public async Task<Result<VoteListResponse>> VotesAsync(
        string? q, string? kind, DateOnly? until, int? limit, string? cursor, string? committee, bool mine, bool broadInterest, CancellationToken ct)
    {
        var bills = await BillsOfAsync(q, committee, mine, ct);
        if (!bills.IsSuccess)
        {
            return bills.Error!;
        }

        var historyKind = VoteListQuery.Kind(kind) switch
        {
            VoteListQuery.All => VoteHistoryKind.All,
            VoteListQuery.Adoptions => VoteHistoryKind.Adoptions,
            _ => VoteHistoryKind.StageResults,
        };
        var page = await queries.VoteHistoryAsync(
            new VoteHistoryFilter(
                bills.Value, historyKind, until, cursor, VoteListQuery.Limit(limit), await appeals.BroadInterestBillsAsync(ct), broadInterest), ct);
        var items = page.Items.Select(i => i.ToResponse()).ToList();
        var words = await RowWordsAsync(items.Select(i => i.Summary.Vote), ct);
        return new VoteListResponse(items.Select(i => i with { Summary = i.Summary with { Vote = Worded(i.Summary.Vote, words) } }).ToList(), page.Total, page.NextCursor,
            page.Lists.All, page.Lists.Marked);
    }

    /// <summary>
    /// Design 8.18, 8.13.1: a vote with its ballots; its bill carries the readable title, as in every list of votes, and a vote on
    /// an amendment the proposal it was on, when that can be told.
    /// </summary>
    public async Task<Result<VoteResponse>> VoteAsync(long id, CancellationToken ct)
    {
        if (await queries.VoteAsync(id, ct) is not { } v)
        {
            return NotFound;
        }

        var summary = v.Summary.ToResponse();
        var bills = v.Summary.Vote.Bills.Select(b => new BillLink(b.Number, b.Title)).ToList();
        var titles = await PlainTitlesAsync(bills.Select(b => b.Number), ct);
        return new VoteResponse(
            Titled(summary, titles),
            v.SittingStartsAt,
            v.AgendaItemTitle,
            v.Factions.Select(f => f.ToResponse()).ToList(),
            v.Ballots.Select(b => b.ToResponse()).ToList(),
            v.ClassificationCorrected,
            bills.Select(b => titles.TryGetValue(b.Number, out var title) ? b with { PlainTitle = title } : b).ToList(),
            v.Debate?.ToResponse())
        {
            Proposal = summary.Vote.Kind == VoteKinds.Amendment ? await ProposalOfAsync(id, ct) : null,
            DebateVote = v.DebateVote?.ToResponse(),
        };
    }

    private async Task<VoteProposalResponse?> ProposalOfAsync(long voteId, CancellationToken ct) =>
        await proposals.OfVoteAsync(voteId, ct) is { } voted
        && (await queries.ProposalsAsync([voted.Proposal.Id], ct)).GetValueOrDefault(voted.Proposal.Id) is { } info
            ? info.ToResponse(voted) : null;

    public async Task<Result<ImportsResponse>> ImportsAsync(CancellationToken ct)
    {
        var info = await queries.ImportsAsync(ct);
        return new ImportsResponse([info.ToResponse(ImportSource)], info.ParliamentDataInvented, await inventedMembers.HoldsInventedMembersAsync(ct));
    }

    /// <summary>
    /// Design 7.2, "What each run brought": the runs of a Vilnius day, today without one; the votes' and the bills' readable
    /// titles as in every list (design 8.13.1).
    /// </summary>
    public async Task<Result<ImportLogResponse>> ImportLogAsync(DateOnly? day, CancellationToken ct)
    {
        var log = await queries.ImportLogAsync(day ?? VilniusTime.DateOf(clock.GetUtcNow()), ct);
        var descriptions = await appeals.DescriptionWritesAsync(VilniusTime.StartOf(log.Day), VilniusTime.StartOf(log.Day.AddDays(1)), ct);
        var items = log.Runs.SelectMany(r => r.Brought).SelectMany(c => c.Items).ToList();
        var titles = await PlainTitlesAsync(
            items.Select(i => i.Vote?.Bill?.Number ?? i.Bill?.Number)
                .Concat(log.Entries.Select(e => e.Vote?.Bill?.Number))
                .Concat(descriptions.Select(d => d.BillNumber)).OfType<string>(), ct);
        var entries = log.Entries.Select(e => new ImportLogEntryResponse(
                e.At, e.Kind, e.Day,
                e.Agenda is { } a ? new ImportLogAgendaResponse(a.Rows, a.Added, a.Changed, a.Removed, a.CreatedBills) : null,
                e.Vote is { } v ? Titled(v.ToResponse(), titles) : null, null, e.Source,
                e.Committee is { } c ? new CommitteeRefResponse(c.Slug, c.Name) : null))
            .Concat(descriptions.Select(d => new ImportLogEntryResponse(
                d.At, d.Change, null, null, null, new BillLink(d.BillNumber, "", titles.GetValueOrDefault(d.BillNumber)), d.Source)))
            .OrderByDescending(e => e.At).ToList();
        BillLink Bill(BillRef b) => new(b.Number, b.Title, titles.GetValueOrDefault(b.Number));
        return new ImportLogResponse(
            log.Day,
            log.Previous,
            log.Next,
            log.Runs.Select(r => new ImportLogRunResponse(
                r.StartedAt, r.FinishedAt, r.Status, r.Interrupted, r.Forced, r.Requests, r.ChangedAnswers, r.Changes,
                r.Brought.Select(c => new ImportLogChangeResponse(
                    c.Kind,
                    c.Count,
                    c.Items.Select(i => new ImportLogItemResponse(
                        i.Count,
                        i.Sitting is { } s ? new ImportLogSittingResponse(s.Id, s.Number, s.At) : null,
                        i.Vote is { } v ? Titled(v.ToResponse(), titles) : null,
                        i.Bill is { } b ? Bill(b) : null,
                        i.Day,
                        i.Topic is { } t ? new ImportLogTopicResponse(t.Title, t.BillNumber, t.Stage) : null,
                        i.Record)).ToList(),
                    c.More)).ToList(),
                r.Problem, r.ProblemDetail)).ToList(),
            entries,
            (log.Problems ?? []).Select(p => new ImportLogProblemResponse(p.FirstAt, p.LastAt, p.Times, p.Source, p.Address, p.Day, p.Code, p.Detail)).ToList());
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>
/// The handler of <c>GET /api/v1/moderation/votes/{id}/classification</c> (design 7.2): the endpoint and the vote page
/// prerendered for a moderator (<see cref="ServerVoteModerationApi"/>) both call it. It applies the moderators' policy to the
/// current request itself (<c>forbidden</c>), so no caller reads it without; over HTTP the endpoint's
/// <c>RequireAuthorization</c> answers first, as it always has.
/// </summary>
internal sealed class VoteClassificationReads(IVoteClassifications classifications, IHttpContextAccessor accessor)
{
    public async Task<Result<VoteClassificationResponse>> StateAsync(long voteId, CancellationToken ct)
    {
        if (!await ServerStaff.IsAllowedAsync(accessor, Policies.Moderator))
        {
            return Error.Forbidden("forbidden");
        }

        var result = await classifications.StateAsync(voteId, ct);
        return result.IsSuccess ? result.Value.ToResponse() : result.Error!;
    }
}

/// <summary>
/// The handler of the moderators' reads of debates (design 8.29.4), <c>GET /api/v1/moderation/votes/{id}/debate</c> and
/// <c>GET /api/v1/moderation/debates</c>: the endpoints and the vote page prerendered for a moderator
/// (<see cref="ServerDebateModerationApi"/>) call it. It applies the moderators' policy to the current request itself.
/// </summary>
internal sealed class DebateReads(IDebateSummaries debates, IHttpContextAccessor accessor)
{
    public async Task<Result<DebateModerationResponse>> StateAsync(long voteId, CancellationToken ct)
    {
        if (!await ServerStaff.IsAllowedAsync(accessor, Policies.Moderator))
        {
            return Error.Forbidden("forbidden");
        }

        var result = await debates.StateAsync(voteId, ct);
        return result.IsSuccess ? new DebateModerationResponse(result.Value.VoteId, result.Value.SittingPageUrl, result.Value.Debate.ToResponse()) : result.Error!;
    }

    public async Task<Result<DebateQueueResponse>> QueueAsync(CancellationToken ct)
    {
        if (!await ServerStaff.IsAllowedAsync(accessor, Policies.Moderator))
        {
            return Error.Forbidden("forbidden");
        }

        var items = await debates.QueueAsync(ct);
        return new DebateQueueResponse(items.Select(i => new DebateQueueItemResponse(i.VoteId, i.HeldAt, i.AgendaItemTitle, i.BillNumber, i.Stage, i.Speakers)).ToList());
    }
}

/// <summary>
/// Server-side <see cref="IDebateModerationApi"/> (design 8.29.4), for pages prerendered for a moderator: <see cref="DebateReads"/>,
/// which applies the policy. A save or a removal is sent by the browser over HTTP.
/// </summary>
internal sealed class ServerDebateModerationApi(DebateReads reads, ErrorMapper errors) : IDebateModerationApi
{
    public async Task<ApiResult<DebateModerationResponse>> GetDebateAsync(long voteId, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.StateAsync(voteId, cancellationToken));

    public async Task<ApiResult<DebateQueueResponse>> QueueAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.QueueAsync(cancellationToken));
}

/// <summary>Server-side <see cref="IParliamentApi"/> for the server-rendered pages: <see cref="ParliamentReads"/>, in-process.</summary>
internal sealed class ServerParliamentApi(ParliamentReads reads, ProposalReads proposals, ErrorMapper errors) : IParliamentApi
{
    public async Task<ApiResult<TermResponse>> GetCurrentTermAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.CurrentTermAsync(cancellationToken));

    public async Task<ApiResult<MpListResponse>> GetMpsAsync(
        string? faction = null, string? committee = null, string? q = null, string? cursor = null, bool mine = false, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MpsAsync(faction, committee, q, cursor, mine, cancellationToken));

    public async Task<ApiResult<MpProfileResponse>> GetMpAsync(string slug, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MpAsync(slug, cancellationToken));

    public async Task<ApiResult<MpVotesResponse>> GetMpVotesAsync(
        string slug, string? q = null, string? kind = null, string? choice = null, DateOnly? until = null, int? limit = null, string? cursor = null,
        string? committee = null, bool mine = false, bool broadInterest = false, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MpVotesAsync(slug, q, kind, choice, until, limit, cursor, committee, mine, broadInterest, cancellationToken));

    public async Task<ApiResult<IReadOnlyList<BodyListItem>>> GetFactionsAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BodiesAsync(BodyKinds.Faction, cancellationToken));

    public async Task<ApiResult<BodyResponse>> GetFactionAsync(string slug, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BodyAsync(BodyKinds.Faction, slug, cancellationToken));

    public async Task<ApiResult<IReadOnlyList<BodyListItem>>> GetCommitteesAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BodiesAsync(BodyKinds.Committee, cancellationToken));

    public async Task<ApiResult<BodyResponse>> GetCommitteeAsync(string slug, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BodyAsync(BodyKinds.Committee, slug, cancellationToken));

    public async Task<ApiResult<BillListResponse>> GetBillsAsync(string? q = null, string? cursor = null, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BillsAsync(q, cursor, cancellationToken));

    public async Task<ApiResult<BillResponse>> GetBillAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BillAsync(number, cancellationToken));

    public async Task<ApiResult<BillProposalsResponse>> GetBillProposalsAsync(string number, int? limit = null, Guid? proposal = null, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await proposals.OfBillAsync(number, limit, proposal, cancellationToken));

    public async Task<ApiResult<BillDebatesResponse>> GetBillDebatesAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BillDebatesAsync(number, cancellationToken));

    public async Task<ApiResult<BillMpsResponse>> GetBillMpsAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BillMpsAsync(number, cancellationToken));

    public async Task<ApiResult<MpProposalsResponse>> GetMpProposalsAsync(string slug, int? limit = null, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MpProposalsAsync(slug, limit, cancellationToken));

    public async Task<ApiResult<VoteListResponse>> GetVotesAsync(
        string? q = null, string? kind = null, DateOnly? until = null, int? limit = null, string? cursor = null, string? committee = null, bool mine = false,
        bool broadInterest = false, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.VotesAsync(q, kind, until, limit, cursor, committee, mine, broadInterest, cancellationToken));

    public async Task<ApiResult<VoteResponse>> GetVoteAsync(long id, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.VoteAsync(id, cancellationToken));
}

/// <summary>
/// Server-side <see cref="IVoteModerationApi"/> (design 7.2), for the vote page prerendered for a moderator:
/// <see cref="VoteClassificationReads"/>, which applies the policy. A correction is sent by the browser over HTTP.
/// </summary>
internal sealed class ServerVoteModerationApi(VoteClassificationReads reads, ErrorMapper errors) : IVoteModerationApi
{
    public async Task<ApiResult<VoteClassificationResponse>> GetClassificationAsync(long voteId, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.StateAsync(voteId, cancellationToken));
}

/// <summary>
/// Server-side <see cref="IMetaApi"/>: <see cref="ParliamentReads.ImportsAsync"/>. The layout asks on every page, so here (not
/// over HTTP) a failure to read it is logged and answered as no notice: it must not take the page down with it.
/// </summary>
internal sealed class ServerMetaApi(ParliamentReads reads, ErrorMapper errors, ILogger<ServerMetaApi> logger) : IMetaApi
{
    public async Task<ApiResult<ImportLogResponse>> GetImportLogAsync(DateOnly? day = null, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ImportLogAsync(day, cancellationToken));

    public async Task<ApiResult<ImportsResponse>> GetImportsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return errors.ToApiResult(await reads.ImportsAsync(cancellationToken));
        }
#pragma warning disable CA1031 // The layout asks on every page; an unreadable notice must not break the page.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Could not read the import state");
            return ApiResult<ImportsResponse>.Ok(new ImportsResponse([], false));
        }
    }
}

/// <summary>
/// Design 7.4: the public API is cached with ETags. The body is serialised once, its hash is the ETag, a matching
/// <c>If-None-Match</c> gets 304, and shared caches may keep it for a minute.
/// </summary>
internal static class PublicJson
{
    public static IResult From<T>(HttpContext http, ErrorMapper errors, Result<T> result) => From(http, errors, result, 60);

    /// <summary>As above; <paramref name="maxAgeSeconds"/> 0 makes caches revalidate every time (numbers that change by the minute).</summary>
    public static IResult From<T>(HttpContext http, ErrorMapper errors, Result<T> result, int maxAgeSeconds)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(result);
        if (!result.IsSuccess)
        {
            return errors.ToResult(result.Error!);
        }

        var options = http.RequestServices.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
        var body = JsonSerializer.SerializeToUtf8Bytes(result.Value, options);
        var etag = "\"" + Convert.ToHexStringLower(SHA256.HashData(body))[..32] + "\"";
        http.Response.Headers.ETag = etag;
        http.Response.Headers.CacheControl = maxAgeSeconds > 0
            ? "public, max-age=" + maxAgeSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "public, no-cache";
        if (http.Request.Headers.IfNoneMatch.Any(v => v is not null && v.Split(',').Select(s => s.Trim()).Contains(etag)))
        {
            return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        }

        return TypedResults.Bytes(body, "application/json; charset=utf-8");
    }
}
