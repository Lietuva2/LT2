namespace Lt2.Parliament;

// What the Parliament module answers for the pages and the public API (design 7.3, 7.4). Codes are lower-case English
// words, stable for the API: kind faction | committee | commission | group | other; vote kind stage-result | amendment |
// procedural | other; stage presentation | consideration | adoption; choice for | against | abstain | did-not-vote;
// position for | against | abstain | free | nobody-voted.

public sealed record TermInfo(int Id, string Name, DateOnly From, DateOnly? To);

public sealed record BodyRef(string Slug, string Name, string Kind);

public sealed record MpRef(string Slug, string FirstName, string LastName);

/// <param name="Sitting">The mandate has not ended; false means "former MP".</param>
public sealed record MpSummary(string Slug, string FirstName, string LastName, string? Gender, bool Sitting, BodyRef? Faction, string? NominatingParty)
{
    /// <summary>A sitting MP of no faction: the Speaker's post or the mixed group's name (design 7.3); null for any other MP, and when neither holds.</summary>
    public string? OutsideFactions { get; init; }
}

public sealed record MpFilter(string? Faction = null, string? Committee = null, string? Query = null, string? Cursor = null, int Limit = 200)
{
    /// <summary>The MPs (by slug) the host narrows the list to ("Tik mano": those a member follows); null for no narrowing.</summary>
    public IReadOnlySet<string>? Slugs { get; init; }
}

public sealed record MpPage(IReadOnlyList<MpSummary> Items, int Total, string? NextCursor);

public sealed record MandateInfo(DateOnly From, DateOnly? To, string? NominatingParty, string? ElectedHow, string? Constituency, int? TermsServed);

public sealed record MembershipInfo(BodyRef Body, string Role, DateOnly From, DateOnly? To, bool Current);

public sealed record ContactInfo(string Kind, string Value);

/// <summary>The counts behind the two statistics; a share is null when there is nothing to count.</summary>
public sealed record MpStatisticsInfo(
    int VotesHeld, int VotesTakenPart, decimal? Participation, int VotesWithFactionPosition, int VotedWithFaction, decimal? WithFaction, int FreeVotes);

public sealed record BillRef(string Number, string Title);

/// <param name="Bill">
/// The bill the row is about: in a list of a bill's votes or of votes by bill (the bill's page, the history, the start page's
/// voted days), that bill; elsewhere the vote's main bill (design 7.2). Null for a vote without a bill.
/// </param>
/// <param name="Bills">Every bill the vote is on, the main one first, then by number: more than one for a vote on a group of items.</param>
public sealed record VoteRef(
    long Id, DateTimeOffset HeldAt, string Wording, string Kind, string? Stage, bool IsConsensus, bool HasResult, BillRef? Bill, IReadOnlyList<BillRef> Bills);

/// <summary>How one faction voted in one vote, by the faction label of the per-MP results.</summary>
public sealed record FactionSplit(string Label, BodyRef? Faction, string Position, int For, int Against, int Abstain, int DidNotVote);

/// <param name="Choice">The MP's choice; null for a vote approved by consensus (no per-MP votes exist).</param>
/// <param name="Faction">The split of the MP's faction in that vote; null without per-MP votes or a faction label.</param>
public sealed record MpVote(VoteRef Vote, string? Choice, FactionSplit? Faction);

/// <param name="Total">The votes the filter finds, its ballot included.</param>
/// <param name="Counts">The votes the filter finds before its ballot: all, and each ballot's.</param>
/// <param name="Lists">How many votes the same filter finds in all and on the marked bills.</param>
public sealed record MpVotePage(IReadOnlyList<MpVote> Items, int Total, MpVoteTally Counts, string? NextCursor, MarkedVotes Lists);

/// <param name="DidNotVote">Votes with a result, not by consensus, where the MP did not vote for, against or abstain.</param>
public sealed record MpVoteTally(int All, int For, int Against, int Abstain, int DidNotVote);

/// <summary>Which of an MP's votes to list (design 7.3, 8.18).</summary>
/// <param name="BillNumbers">The bills a search of bills kept (design 8.12.5); a vote is found by any of its bills. Null: no search.</param>
/// <param name="Until">The last Vilnius day included.</param>
/// <param name="Choice">The MP's ballot (<c>BallotChoices</c>); null for every vote.</param>
/// <param name="Marked">The bills marked "Aktualus" (8.13.4, the Appeals module's), to count and, with <paramref name="MarkedOnly"/>, to keep.</param>
public sealed record MpVoteFilter(
    IReadOnlyCollection<string>? BillNumbers, VoteHistoryKind Kind, DateOnly? Until, string? Choice, string? Cursor, int Limit,
    IReadOnlyCollection<string> Marked, bool MarkedOnly);

/// <summary>"Aktualūs (n) · Visi (m)" over a list of votes (design 8.18): what the same filter finds in all, and on the marked bills.</summary>
public sealed record MarkedVotes(int All, int Marked);

public sealed record MpProfile(
    MpSummary Mp,
    TermInfo Term,
    MandateInfo Mandate,
    IReadOnlyList<MembershipInfo> Memberships,
    IReadOnlyList<ContactInfo> Contacts,
    MpStatisticsInfo? Statistics,
    IReadOnlyList<MpVote> RecentVotes);

public sealed record BodySummary(string Slug, string Name, string Kind, int Members);

public sealed record BodyMember(MpRef Mp, string Role, DateOnly From, DateOnly? To, bool Current);

public sealed record FactionVote(VoteRef Vote, FactionSplit Split);

/// <param name="RecentVotes">For a faction, its split in the latest recorded votes; empty for other bodies.</param>
public sealed record BodyDetail(BodySummary Body, TermInfo Term, IReadOnlyList<BodyMember> Members, IReadOnlyList<FactionVote> RecentVotes);

public sealed record BillSummary(string Number, string Title, DateTimeOffset? LastVoteAt);

public sealed record BillPage(IReadOnlyList<BillSummary> Items, int Total, string? NextCursor);

public sealed record VoteTotalsInfo(int? For, int? Against, int? Abstain, int? Voted, int? Seats);

/// <param name="OfficialNote">The Seimas's own comment, for example that per-MP votes do not match the protocol totals.</param>
public sealed record VoteSummary(VoteRef Vote, VoteTotalsInfo Totals, string? OfficialNote)
{
    /// <summary>
    /// e-seimas's status says that this vote adopted the bill, though the open data words it "Sprendimas nepriimtas" and its
    /// numbers alone do not tell (design 7.2, "How a bill ended").
    /// </summary>
    public bool AdoptedByStatus { get; init; }
}

public sealed record BillDetail(string Number, string Title, string? ESeimasUrl, IReadOnlyList<VoteSummary> Votes)
{
    /// <summary>The day its first text was registered (design 7.2); null while not known.</summary>
    public DateOnly? RegisteredOn { get; init; }

    /// <summary>Who initiated it (design 7.2); empty while not known.</summary>
    public IReadOnlyList<BillInitiatorInfo> Initiators { get; init; } = [];

    /// <summary>The bills the Seimas considers together with it (design 7.2, 8.12.1), by number.</summary>
    public IReadOnlyList<BillRef> Together { get; init; } = [];

    /// <summary>The act the Seimas adopted from it (design 7.2, <c>LegalActMatch</c>); null when none matches.</summary>
    public LegalActInfo? Act { get; init; }

    /// <summary>How much of what was said about it has summaries (design 8.29.5); null when none has.</summary>
    public BillDebatesInfo? Debates { get; init; }
}

/// <summary>One of those who initiated a bill (design 7.2): an MP by the name the site has, or an institution.</summary>
public sealed record BillInitiatorInfo(string Name, MpRef? Mp);

/// <summary>
/// The debates on a bill that have summaries (design 8.29.5): how many, how many speakers' summaries they hold, and the stage
/// (<c>BillStages</c>, null for none) and time of the vote the latest one stands on.
/// </summary>
public sealed record BillDebatesInfo(int Debates, int Summaries, string? LatestStage, DateTimeOffset LatestAt);

/// <summary>One debate on a bill with the vote it stands on (design 8.29.3, "On one vote").</summary>
public sealed record BillDebateInfo(VoteSummary Vote, string AgendaItemTitle, DebateInfo Debate);

/// <summary>An act the Seimas adopted, as the Register of Legal Acts lists it (design 7.2).</summary>
public sealed record LegalActInfo(
    string Kind, string Number, string Title, DateOnly AdoptedOn, DateOnly? PublishedOn, DateOnly? InForceOn, string? InForceNote, DateOnly? RepealedOn,
    string? TarCode, string Url);

/// <summary>One author of a proposal (design 7.2): the name as the source writes it, and the MP it matches, if any.</summary>
public sealed record ProposalAuthorInfo(string Name, MpRef? Mp);

/// <summary>
/// A proposal made to a bill (design 7.2, 8.12.1): its date, the revision it is made to, its e-seimas document, whether it was
/// withdrawn, and who made it: the MPs, or the sending institution.
/// </summary>
public sealed record ProposalInfo(Guid Id, DateOnly RegisteredOn, string Revision, string Url, bool Withdrawn, IReadOnlyList<ProposalAuthorInfo> Authors, string? Institution);

/// <summary>
/// A bill an MP made proposals to (design 7.3, owner 2026-12-15): the date of the MP's latest one to it, how many, how many of
/// them were withdrawn, and how many were made with other authors.
/// </summary>
public sealed record MpProposalBill(BillRef Bill, DateOnly LatestOn, int Count, int Withdrawn, int Joint);

/// <summary>The bills an MP made proposals to, latest first, <c>limit</c> of them, and how many bills in all.</summary>
public sealed record MpProposals(IReadOnlyList<MpProposalBill> Items, int Total);

public sealed record BallotInfo(MpRef Mp, string? FactionLabel, string Choice);

/// <param name="ClassificationCorrected">A moderator corrected the vote's kind or stage (design 7.2); the page says so, never who.</param>
/// <param name="Debate">
/// Who spoke on the vote's agenda item and what they said (design 8.29); null when nobody spoke, or when the debate stands on
/// another of the item's votes, <paramref name="DebateVote"/>.
/// </param>
public sealed record VoteDetail(
    VoteSummary Summary, DateTimeOffset SittingStartsAt, string AgendaItemTitle, IReadOnlyList<FactionSplit> Factions, IReadOnlyList<BallotInfo> Ballots,
    bool ClassificationCorrected = false, DebateInfo? Debate = null, VoteRef? DebateVote = null);

/// <summary>
/// A vote's debate (design 8.29.3): the first speech's start and the last one's end, the stenogram's address, the summaries'
/// source (<c>DescriptionSources</c>) and when they were written, both null while there are none, and the speakers in the
/// order of their first speech.
/// </summary>
public sealed record DebateInfo(
    DateTimeOffset? From, DateTimeOffset? To, string? StenogramUrl, string? Source, DateTimeOffset? WrittenAt, IReadOnlyList<DebateSpeakerInfo> Speakers);

/// <summary>
/// One speaker of a debate (design 8.29.3): the MP (null for anyone else, or an MP the import does not know; a presenter
/// by name), the name as given, a presenter's post (<c>DebateRules.Post</c>), the faction of their ballot at this vote, where the card stands (<c>DebateColumns</c>,
/// <c>DebatePlaceBases</c>, the ballot for the basis <c>ballot</c>), the motive and the summary when written, and what they
/// were answered, when they were.
/// </summary>
public sealed record DebateSpeakerInfo(
    string Key, MpRef? Mp, string Name, string? Role, string? FactionLabel, string Column, string Basis, string? Choice, string? Motive, string? Text,
    int Speeches, DebateReplyInfo? Reply = null);

/// <summary>
/// The answer a speaker was given (design 8.29.2): who gave it (<paramref name="Key"/>, the MP when it is one, the name, a
/// presenter's post, and the faction of an MP's ballot at this vote) and what they said.
/// </summary>
public sealed record DebateReplyInfo(string Key, MpRef? Mp, string Name, string? Role, string? FactionLabel, string Text);

/// <summary>Which votes the history lists (design 8.18).</summary>
public enum VoteHistoryKind
{
    /// <summary>The stage results on bills (the default, what "Balsuota" shows).</summary>
    StageResults,

    /// <summary>The stage results of adoption.</summary>
    Adoptions,

    /// <summary>Every vote, with or without a bill.</summary>
    All,
}

/// <param name="BillNumbers">The bills a search of bills kept (design 8.12.5, found by the Appeals module); a vote without a bill never matches. Null: no search.</param>
/// <param name="Until">The last Vilnius day included.</param>
/// <param name="Marked">The bills marked "Aktualus" (8.13.4, the Appeals module's), to count and, with <paramref name="MarkedOnly"/>, to keep.</param>
public sealed record VoteHistoryFilter(
    IReadOnlyCollection<string>? BillNumbers, VoteHistoryKind Kind, DateOnly? Until, string? Cursor, int Limit, IReadOnlyCollection<string> Marked, bool MarkedOnly);

/// <summary>One row of the history: a vote on several bills (a group of items) is one row for each of them, a vote without a bill one row.</summary>
public sealed record VoteHistoryItem(VoteSummary Summary, string AgendaItemTitle);

public sealed record VoteHistoryPage(IReadOnlyList<VoteHistoryItem> Items, int Total, string? NextCursor, MarkedVotes Lists);

/// <param name="LastSuccessAt">When the last successful import finished.</param>
/// <param name="ParliamentDataInvented">The data came from the stand-in.</param>
public sealed record ImportsInfo(DateTimeOffset? LastSuccessAt, DateTimeOffset? LastRunAt, string? LastRunStatus, bool ParliamentDataInvented);

/// <summary>A sitting named in the import log: its number and when it started, or is planned to start.</summary>
public sealed record ImportLogSitting(long Id, string? Number, DateTimeOffset? At);

/// <summary>
/// One thing of one kind a run brought (design 7.2, "What each run brought"): a sitting, a vote or a bill when the kind is about
/// one, a day for the approved agenda, the agenda item speeches were given on, the kind of record another change touched
/// (<see cref="ImportRecordKinds"/>); with how many rows (agenda items added to a sitting, for example).
/// </summary>
public sealed record ImportLogItem(
    int Count, ImportLogSitting? Sitting, VoteRef? Vote, BillRef? Bill, DateOnly? Day, ImportLogTopic? Topic = null, string? Record = null);

/// <summary>An agenda item named in the import log: its title, its bill's number and its stage as the Seimas gives them.</summary>
public sealed record ImportLogTopic(string Title, string? BillNumber, string? Stage);

/// <summary>
/// What a run brought of one kind (<see cref="ImportChangeKinds"/>): the total, and the first <see cref="ImportLog.ItemsShown"/>
/// things it is about (none for a kind that is only a count).
/// </summary>
/// <param name="More">How many more things it is about than <paramref name="Items"/> names.</param>
public sealed record ImportLogChange(string Kind, int Count, IReadOnlyList<ImportLogItem> Items, int More);

/// <param name="Interrupted">A failed run that was cut off (the process stopped), not failed by the service.</param>
/// <param name="Forced">An administrator started it by hand, forcing parts of the walk (design 7.2).</param>
/// <param name="ChangedAnswers">Answers that differed from the one last applied for their request; null for a run from before runs noted
/// what they brought, whose <paramref name="Changes"/> are then all the log knows.</param>
/// <param name="Problem">Why a failed run failed, one of <see cref="ImportProblems"/>; null for any other run.</param>
/// <param name="ProblemDetail">The problem's detail (the request and what came back); never the text of a fault of the server.</param>
public sealed record ImportLogRun(
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string Status, bool Interrupted, bool Forced, int Requests, int? ChangedAnswers,
    int Changes, IReadOnlyList<ImportLogChange> Brought, string? Problem = null, string? ProblemDetail = null);

/// <summary>
/// A read of an e-seimas document that failed or was held (design 7.2): what was read (<see cref="ReadingSources"/>), its
/// address, its sitting day when known, why (<see cref="ReadingProblems"/>) with the detail, and when: first and last on the
/// day, and how many times.
/// </summary>
public sealed record ImportLogProblem(
    DateTimeOffset FirstAt, DateTimeOffset LastAt, int Times, string Source, string Address, DateOnly? Day, string Code, string? Detail);

/// <summary>What a save of a day's agenda entered from e-seimas left (design 8.4): the day's bills and what changed.</summary>
public sealed record ImportLogAgenda(int Rows, int Added, int Changed, int Removed, int CreatedBills);

/// <summary>
/// One thing entered from e-seimas on the day (design 7.2, "What each run brought"), never who: a day's agenda
/// (<see cref="ImportLogEntryKinds.AgendaEntered"/>, with <see cref="Day"/> and <see cref="Agenda"/>), a committee's day's agenda
/// (<see cref="ImportLogEntryKinds.CommitteeAgendaEntered"/>, also with the <see cref="Committee"/>) or a debate's summaries
/// (<see cref="ImportLogEntryKinds.DebateSummaries"/>, with the <see cref="Vote"/> of its item that it stands on and the
/// <see cref="Source"/>, one of <c>DescriptionSources</c>). The host adds the descriptions, which are the Appeals module's.
/// </summary>
public sealed record ImportLogEntry(
    DateTimeOffset At, string Kind, DateOnly? Day, ImportLogAgenda? Agenda, VoteRef? Vote, string? Source, CommitteeRef? Committee = null);

/// <summary>
/// The import runs of one Vilnius day, newest first, what was entered from e-seimas that day (newest first), the nearest days
/// before and after it that had runs, and the e-seimas reads that failed or were held that day (newest first).
/// </summary>
public sealed record ImportLog(
    DateOnly Day, DateOnly? Previous, DateOnly? Next, IReadOnlyList<ImportLogRun> Runs, IReadOnlyList<ImportLogEntry> Entries,
    IReadOnlyList<ImportLogProblem>? Problems = null)
{
    /// <summary>How many things of one kind a run names; the rest are counted.</summary>
    public const int ItemsShown = 10;
}

/// <summary>Read side of the Parliament module, for the public API and the pages. Null means not found.</summary>
public interface IParliamentQueries
{
    Task<TermInfo?> CurrentTermAsync(CancellationToken cancellationToken);

    /// <summary>MPs of the current term in Lithuanian alphabetical order of last name; never ordered by a statistic.</summary>
    Task<MpPage> MpsAsync(MpFilter filter, CancellationToken cancellationToken);

    Task<MpProfile?> MpAsync(string slug, CancellationToken cancellationToken);

    Task<MpVotePage?> MpVotesAsync(string slug, MpVoteFilter filter, CancellationToken cancellationToken);

    /// <param name="kind"><c>faction</c> or <c>committee</c>.</param>
    Task<IReadOnlyList<BodySummary>> BodiesAsync(string kind, CancellationToken cancellationToken);

    Task<BodyDetail?> BodyAsync(string kind, string slug, CancellationToken cancellationToken);

    /// <param name="billNumbers">The bills a search of bills kept (design 8.12.5, found by the Appeals module); null for no search.</param>
    Task<BillPage> BillsAsync(IReadOnlyCollection<string>? billNumbers, string? cursor, int limit, CancellationToken cancellationToken);

    Task<BillDetail?> BillAsync(string number, CancellationToken cancellationToken);

    /// <summary>The bills the Seimas considers together with this one, as <see cref="BillDetail.Together"/> has them, alone; none for an unknown bill.</summary>
    Task<IReadOnlyList<BillRef>> TogetherAsync(string number, CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.29.5: the debates with summaries on the agenda items of a bill's votes, the latest first, each with the vote it
    /// stands on; null for an unknown bill.
    /// </summary>
    Task<IReadOnlyList<BillDebateInfo>?> BillDebatesAsync(string number, CancellationToken cancellationToken);

    /// <summary>
    /// The given proposals with who made each (design 7.2, 8.33.1), by id; an unknown one is missing. Which are open, and their
    /// descriptions: <see cref="IBillProposals"/>.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, ProposalInfo>> ProposalsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The bills an MP made proposals to (design 7.3), latest first, at most <paramref name="limit"/>; null for an unknown MP.</summary>
    Task<MpProposals?> MpProposalsAsync(string slug, int limit, CancellationToken cancellationToken);

    Task<VoteDetail?> VoteAsync(long id, CancellationToken cancellationToken);

    /// <summary>
    /// The history of votes, newest first (design 8.18), read and counted in the database a part at a time; at most 300
    /// in one part.
    /// </summary>
    Task<VoteHistoryPage> VoteHistoryAsync(VoteHistoryFilter filter, CancellationToken cancellationToken);

    Task<ImportsInfo> ImportsAsync(CancellationToken cancellationToken);

    /// <summary>Design 7.2, "What each run brought": the import runs started on a Vilnius day and what each changed.</summary>
    Task<ImportLog> ImportLogAsync(DateOnly day, CancellationToken cancellationToken);

    /// <summary>
    /// Stage-result votes on bills held on the last <paramref name="days"/> Vilnius days that had one, however long ago,
    /// newest first (design 8.7 "Paskutiniai balsavimai"); one for each bill of a vote on several (a group of items); at most 200.
    /// </summary>
    Task<IReadOnlyList<VoteSummary>> StageResultsOfLastDaysAsync(int days, CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.7, 8.11.1, 8.12.5 (owner, 2026-12-01, 2026-12-29): for the rows of the lists, every stage-result vote on the given
    /// bills, the latest of each bill on each Vilnius day (<see cref="Domain.DayStageResultRules"/>); a vote on a group of items
    /// counts for every bill of the group (design 7.2).
    /// </summary>
    Task<IReadOnlyList<DayStageResult>> StageResultsOfAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);

    /// <summary>
    /// When the upcoming agenda was last read: the later of the last good read of a day's agenda document and the last
    /// save of an entered day, with that one's address (design 8.4, 8.11.1).
    /// </summary>
    Task<AgendaReadInfo> AgendaReadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.26.1: the numbers of the bills on the agenda of a sitting of <paramref name="term"/> held from <paramref name="from"/>
    /// to <paramref name="to"/> (Vilnius days, inclusive).
    /// </summary>
    /// <param name="term">The current term, as <see cref="CurrentTermAsync"/> gave it: the caller reads it once for all its reads.</param>
    Task<IReadOnlyList<string>> BillsDiscussedAsync(TermInfo term, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>The given votes with their totals, by id; unknown ids are missing.</summary>
    Task<IReadOnlyDictionary<long, VoteSummary>> VotesAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.26.3: every faction of <paramref name="term"/> with a recorded vote held in the period, its unity and the votes
    /// where it split most, in order of its seats today, then by name.
    /// </summary>
    /// <param name="term">The current term, as <see cref="CurrentTermAsync"/> gave it: the caller reads it once for all its reads.</param>
    Task<IReadOnlyList<FactionUnityInfo>> FactionUnityAsync(TermInfo term, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// Design 8.26.4: every MP's ballot and every faction's position at the given votes, with the MPs as the list shows them
    /// (today's faction, or the last one for a former MP). Public data about a public office.
    /// </summary>
    Task<VoteBallotsInfo> BallotsAtAsync(IReadOnlyCollection<long> voteIds, CancellationToken cancellationToken);
}

/// <summary>
/// The Seimas's stage result on a bill on one Vilnius day (design 8.7, 8.11.1): the vote, whether it was a consensus, whether
/// its per-MP results are read, and its totals.
/// </summary>
/// <param name="Stage">The stage the Seimas voted on (<c>BillStages</c>), which a planned row then shows (owner, 2026-12-01).</param>
public sealed record DayStageResult(string BillNumber, DateOnly Day, long VoteId, DateTimeOffset HeldAt, bool IsConsensus, bool HasResult, VoteTotalsInfo Totals, string? Stage = null);

/// <summary>A faction's unity over a period (design 8.26.3); <paramref name="Share"/> null with no vote with a position.</summary>
/// <param name="Seats">Its members today.</param>
/// <param name="SmallSample">Fewer than 20 votes with a position.</param>
public sealed record FactionUnityInfo(
    BodyRef Faction, int Seats, int VotesWithPosition, int FreeVotes, decimal? Share, bool SmallSample, IReadOnlyList<FactionSplitVote> MostSplit);

/// <summary>A vote where a faction split: its position (<c>free</c> included) and its members' counts.</summary>
public sealed record FactionSplitVote(VoteRef Vote, string AgendaItemTitle, string Position, int For, int Against, int Abstain);

/// <summary>One MP's ballot at a vote: <c>for</c>, <c>against</c>, <c>abstain</c> or <c>did-not-vote</c>.</summary>
public sealed record VoteBallot(long VoteId, string MpSlug, string Choice);

/// <summary>One faction's position at a vote (design 7.3): <c>for</c>, <c>against</c>, <c>abstain</c>, <c>free</c> or <c>nobody-voted</c>.</summary>
public sealed record VoteFactionPosition(long VoteId, BodyRef Faction, string Position);

/// <summary>The ballots and faction positions at some votes, with every MP named in them and every faction's seats today.</summary>
public sealed record VoteBallotsInfo(
    IReadOnlyList<VoteBallot> Ballots,
    IReadOnlyList<VoteFactionPosition> FactionPositions,
    IReadOnlyDictionary<string, MpSummary> Mps,
    IReadOnlyDictionary<string, int> Seats);

/// <summary>
/// The last read of the upcoming agenda (design 8.4): the last good read of an agenda document or the last entered day's save,
/// whichever is later, and its address; both null when it was never read nor entered.
/// </summary>
public sealed record AgendaReadInfo(DateTimeOffset? ReadAt, string? SourceUrl);
