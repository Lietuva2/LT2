namespace Lt2.Api.Contracts.Parliament;

// Design 7.4: the public parliament API. Codes are lower-case English words: kind faction | committee | commission |
// group | other; vote kind stage-result | amendment | procedural | other; stage presentation | consideration | adoption;
// choice for | against | abstain | did-not-vote; position for | against | abstain | free | nobody-voted.

public sealed record TermResponse(int Id, string Name, DateOnly From, DateOnly? To);

public sealed record BodyLink(string Slug, string Name, string Kind);

public sealed record MpLink(string Slug, string FirstName, string LastName);

/// <param name="Sitting">False for a former MP (the mandate ended).</param>
public sealed record MpListItem(string Slug, string FirstName, string LastName, string? Gender, bool Sitting, BodyLink? Faction, string? NominatingParty)
{
    /// <summary>A sitting MP of no faction: the Speaker's post or the mixed group's name (design 7.3); null for any other MP, and when neither holds.</summary>
    public string? OutsideFactions { get; init; }
}

public sealed record MpListResponse(IReadOnlyList<MpListItem> Items, int Total, string? NextCursor);

public sealed record MandateResponse(DateOnly From, DateOnly? To, string? NominatingParty, string? ElectedHow, string? Constituency, int? TermsServed);

public sealed record MembershipResponse(BodyLink Body, string Role, DateOnly From, DateOnly? To, bool Current);

public sealed record ContactResponse(string Kind, string Value);

/// <summary>The two statistics with their counts (design 7.3). A share is null when there is nothing to count.</summary>
public sealed record MpStatisticsResponse(
    int VotesHeld, int VotesTakenPart, decimal? Participation, int VotesWithFactionPosition, int VotedWithFaction, decimal? WithFaction, int FreeVotes);

/// <summary>A bill in a list; <c>PlainTitle</c> is its readable title (design 8.13.1) when its record is open or closed and has one.</summary>
public sealed record BillLink(string Number, string Title, string? PlainTitle = null)
{
    /// <summary>Whether the bill is marked "Aktualus" (design 8.13.4), said in the lists of votes; left out when it is not and elsewhere.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool BroadInterest { get; init; }

    /// <summary>What the bill is about (design 8.13.5), at the end of its row's tags; left out when it has none and outside the lists of votes and of proposals.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Tags { get; init; }
}

public sealed record VoteLink(long Id, DateTimeOffset HeldAt, string Wording, string Kind, string? Stage, bool IsConsensus, bool HasResult, BillLink? Bill, int OtherBills = 0)
{
    /// <summary>
    /// In a list by vote (an MP's votes, a faction's), the numbers of the bills marked "Aktualus" of a vote on several
    /// (design 8.13.4): the row names one bill, and the mark may be another's. Left out for a vote on one bill, or when none is.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public IReadOnlyList<string>? MarkedBills { get; init; }
}

public sealed record FactionSplitResponse(string Label, BodyLink? Faction, string Position, int For, int Against, int Abstain, int DidNotVote);

/// <param name="Choice">Null for a vote approved by consensus: no per-MP votes exist.</param>
public sealed record MpVoteResponse(VoteLink Vote, string? Choice, FactionSplitResponse? Faction);

/// <param name="Total">How many votes the search, the kind, the day and the ballot find.</param>
/// <param name="Counts">The votes found before the ballot is chosen: all of them, and each ballot's, so the page's links add up.</param>
/// <param name="AllTotal">How many the same request finds without <c>broadInterest</c>.</param>
/// <param name="BroadInterestTotal">How many of <paramref name="AllTotal"/> are on a bill marked "Aktualus" (design 8.13.4).</param>
public sealed record MpVotesResponse(
    IReadOnlyList<MpVoteResponse> Items, int Total, MpVoteCounts Counts, string? NextCursor, int AllTotal = 0, int BroadInterestTotal = 0);

/// <param name="All">Every vote found, decisions by consensus and votes without a result included.</param>
/// <param name="DidNotVote">Votes with a result, not by consensus, where the MP did not vote for, against or abstain.</param>
public sealed record MpVoteCounts(int All, int For, int Against, int Abstain, int DidNotVote);

/// <param name="ManagedSince">
/// Design 8.5.2: since when the profile is taken over ("Profilį tvarko Seimo narys arba jo biuras"), the one public trace of
/// a link; null for a profile nobody took over, which says nothing about joining. Never which account.
/// </param>
/// <param name="Followers">How many members follow the MP (design 8.11.2): a number only, never who.</param>
public sealed record MpProfileResponse(
    MpListItem Mp,
    TermResponse Term,
    MandateResponse Mandate,
    IReadOnlyList<MembershipResponse> Memberships,
    IReadOnlyList<ContactResponse> Contacts,
    MpStatisticsResponse? Statistics,
    IReadOnlyList<MpVoteResponse> RecentVotes,
    DateTimeOffset? ManagedSince = null,
    int Followers = 0);

public sealed record BodyListItem(string Slug, string Name, string Kind, int Members);

public sealed record BodyMemberResponse(MpLink Mp, string Role, DateOnly From, DateOnly? To, bool Current);

public sealed record FactionVoteResponse(VoteLink Vote, FactionSplitResponse Split);

public sealed record BodyResponse(BodyListItem Body, TermResponse Term, IReadOnlyList<BodyMemberResponse> Members, IReadOnlyList<FactionVoteResponse> RecentVotes)
{
    /// <summary>A committee's days from today to 14 days ahead: its sittings and the bills entered for each (design 8.32.4); empty for a faction.</summary>
    public IReadOnlyList<CommitteeDayResponse> Sittings { get; init; } = [];

    /// <summary>A committee's latest 20 conclusions, newest first (design 8.32.4); empty for a faction.</summary>
    public IReadOnlyList<CommitteeConclusionResponse> Conclusions { get; init; } = [];
}

public sealed record BillListItem(string Number, string Title, DateTimeOffset? LastVoteAt);

public sealed record BillListResponse(IReadOnlyList<BillListItem> Items, int Total, string? NextCursor);

public sealed record VoteTotalsResponse(int? For, int? Against, int? Abstain, int? Voted, int? Seats);

/// <param name="OfficialNote">The Seimas's own comment, for example that per-MP votes do not match the protocol totals.</param>
public sealed record VoteSummaryResponse(VoteLink Vote, VoteTotalsResponse Totals, string? OfficialNote)
{
    /// <summary>
    /// e-seimas's status says that this vote adopted the bill, though the open data words it "Sprendimas nepriimtas" and its
    /// numbers alone do not tell (design 7.2, "How a bill ended").
    /// </summary>
    public bool AdoptedByStatus { get; init; }
}

/// <param name="Planned">The bill's current planned date (design 8.11.1: "Planuojama …"), from today on; null when none.</param>
/// <param name="PlannedAgendaUrl">
/// Where the planned date is published (design 8.4): for a date staff entered, the day's agenda document; for a date read
/// from the agenda page, the page it was last read from (owner 2026-11-16), not <see cref="Appeals.PlannedDateResponse.SourceUrl"/>,
/// which is then the row's e-seimas document (assumption A5). Null for a moderator's date, without a planned date, or when
/// the agenda page was never read.
/// </param>
public sealed record BillResponse(
    string Number, string Title, string? ESeimasUrl, IReadOnlyList<VoteSummaryResponse> Votes, Appeals.PlannedDateResponse? Planned = null,
    string? PlannedAgendaUrl = null)
{
    /// <summary>The day its first text was registered in the Seimas (design 7.2); null while not known.</summary>
    public DateOnly? RegisteredOn { get; init; }

    /// <summary>Who initiated it (design 7.2), as its first text names them: MPs, or the Government with its ministry, the President or a committee; empty while not known.</summary>
    public IReadOnlyList<BillInitiatorResponse> Initiators { get; init; } = [];

    /// <summary>Its main committee, next committee day and latest conclusion (design 8.32.4); null when the site holds none of them.</summary>
    public BillCommitteeResponse? Committee { get; init; }

    /// <summary>
    /// The bills the Seimas considers together with it (design 7.2, 8.12.1): sub-items of one agenda item, or bills of one vote
    /// on a group of items; by number, each with its readable title when it has one. Empty when there are none.
    /// </summary>
    public IReadOnlyList<BillLink> Together { get; init; } = [];

    /// <summary>The act the Seimas adopted from it, as the Register of Legal Acts lists it (design 7.2, 8.12.1); null when none matches.</summary>
    public BillActResponse? Act { get; init; }

    /// <summary>How much of what was said about it in the Seimas has summaries (design 8.29.5); null when none has. The debates: <c>GET …/debates</c>.</summary>
    public BillDebatesSummaryResponse? Debates { get; init; }
}

/// <summary>One of those who initiated a bill (design 7.2): the name, and the MP's profile; an institution has none.</summary>
public sealed record BillInitiatorResponse(string Name, MpLink? Mp);

/// <summary>
/// An act the Seimas adopted (design 7.2): its kind and number (<c>Įstatymas</c>, <c>XV-1325</c>), title, the day it was
/// adopted, published in the Register of Legal Acts (TAR) and comes into force, TAR's note on parts that come into force on
/// other days, the day it ceases to be in force, TAR's code and its address on e-tar.lt.
/// </summary>
public sealed record BillActResponse(
    string Kind, string Number, string Title, DateOnly AdoptedOn, DateOnly? PublishedOn, DateOnly? InForceOn, string? InForceNote, DateOnly? RepealedOn,
    string? TarCode, string Url);

/// <summary>
/// A bill an MP made proposals to (design 7.3): the date of the MP's latest one, how many, how many were withdrawn and how many
/// were made with other authors.
/// </summary>
public sealed record MpProposalBillResponse(BillLink Bill, DateOnly LatestOn, int Count, int Withdrawn, int Joint);

/// <summary>The bills an MP made proposals to, latest first, as many as asked, and how many bills in all.</summary>
public sealed record MpProposalsResponse(IReadOnlyList<MpProposalBillResponse> Items, int Total);

/// <summary>One vote of the history (design 8.18); <paramref name="AgendaItemTitle"/> names a vote without a bill.</summary>
public sealed record VoteListItem(VoteSummaryResponse Summary, string AgendaItemTitle);

/// <param name="Total">How many votes the search, the kind and the day find in all.</param>
/// <param name="AllTotal">How many the same request finds without <c>broadInterest</c>.</param>
/// <param name="BroadInterestTotal">How many of <paramref name="AllTotal"/> are on a bill marked "Aktualus" (design 8.13.4).</param>
public sealed record VoteListResponse(IReadOnlyList<VoteListItem> Items, int Total, string? NextCursor, int AllTotal = 0, int BroadInterestTotal = 0);

public sealed record BallotResponse(MpLink Mp, string? FactionLabel, string Choice);

/// <param name="ClassificationCorrected">
/// A moderator corrected the vote's kind or stage (design 7.2); the page says "Klasifikaciją pataisė moderatoriai", never who.
/// </param>
/// <param name="Bills">
/// Every bill the vote is on, the main one (<c>Summary.Vote.Bill</c>) first, then by number: more than one for a vote on a group
/// of items (design 7.2), which the page names; empty for a vote without a bill.
/// </param>
/// <param name="Debate">
/// Who spoke on the vote's agenda item and what they said (design 8.29.3); null when nobody spoke, or when the debate stands on
/// another of the item's votes (<c>DebateVote</c>).
/// </param>
public sealed record VoteResponse(
    VoteSummaryResponse Summary, DateTimeOffset SittingStartsAt, string AgendaItemTitle, IReadOnlyList<FactionSplitResponse> Factions, IReadOnlyList<BallotResponse> Ballots,
    bool ClassificationCorrected = false, IReadOnlyList<BillLink>? Bills = null, DebateResponse? Debate = null)
{
    /// <summary>For a vote on an amendment, the proposal it was on (design 8.18); null when the vote may have been on another one.</summary>
    public VoteProposalResponse? Proposal { get; init; }

    /// <summary>The vote on the same agenda item that carries its debate (design 8.29.3, "On one vote"); null when this one does, or nobody spoke.</summary>
    public VoteLink? DebateVote { get; init; }
}

/// <summary>
/// The proposal a vote was on: its bill, day, e-seimas document and makers as in <see cref="BillProposalResponse"/>, and its short
/// description when it has one.
/// </summary>
/// <param name="Part">The part of it the vote names ("3 straipsnis"); null for the whole.</param>
public sealed record VoteProposalResponse(
    Guid Id, string BillNumber, string? Part, DateOnly RegisteredOn, string Url, IReadOnlyList<ProposalAuthorResponse> Authors, string? Institution)
{
    /// <summary>What it would change, in a short title; null, with <see cref="Text"/>, while nobody has described it.</summary>
    public string? Title { get; init; }

    public string? Text { get; init; }

    /// <summary>Who wrote the description: <c>ai</c> or <c>moderator</c>; null without one.</summary>
    public string? Source { get; init; }
}
