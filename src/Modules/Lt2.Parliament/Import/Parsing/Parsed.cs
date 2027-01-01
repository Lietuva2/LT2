using Lt2.Parliament.Domain;

namespace Lt2.Parliament.Import.Parsing;

// What the parsers return: the Seimas data as read, with Seimas identifiers, before any of our own keys exist.

internal sealed record ParsedTerm(int Id, string Name, DateOnly From, DateOnly? To);

internal sealed record ParsedMember(
    long PersonId,
    string FirstName,
    string LastName,
    string? Gender,
    DateOnly From,
    DateOnly? To,
    string? NominatingParty,
    string? ElectedHow,
    string? Constituency,
    int? TermsServed,
    IReadOnlyList<ParsedMembership> Memberships,
    IReadOnlyList<ParsedContact> Contacts);

internal sealed record ParsedMembership(long BodyId, string BodyName, BodyKind Kind, string Role, DateOnly From, DateOnly? To);

internal sealed record ParsedContact(string Kind, string Value);

internal sealed record ParsedSession(long Id, string Name, DateOnly From, DateOnly? To);

/// <summary>A sitting of a session; <paramref name="StartsAt"/> is null while it has not started (register P7).</summary>
/// <summary>A sitting; <paramref name="StenogramUrl"/> is its stenogram's e-seimas address once published (design 8.29.4).</summary>
internal sealed record ParsedSitting(long Id, string? Number, string? Kind, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, string? StenogramUrl = null);

/// <summary>The planned time of the sitting an agenda is for (<c>laikas_nuo</c>, <c>laikas_iki</c>, register A8, A9).</summary>
internal sealed record ParsedPlannedTimes(DateTimeOffset? From, DateTimeOffset? To);

internal sealed record ParsedAgendaItem(long Id, string? Number, string Title, string? Stage, string? BillNumber, string? BillUrl);

/// <param name="Groups">The groups of items ("Klausimų grupė") some vote was listed under, by <c>kl_gr_id</c>.</param>
/// <param name="Speeches">Who spoke under the discussions of the kept items (design 8.29.1).</param>
internal sealed record ParsedProceedings(
    IReadOnlyList<ParsedAgendaItem> Items, IReadOnlyList<ParsedVoteReference> Votes, IReadOnlyDictionary<long, ParsedItemGroup> Groups,
    IReadOnlyList<ParsedSpeech> Speeches);

/// <summary>
/// One speech in a discussion (design 8.29.1): <paramref name="PersonId"/> is the MP's <c>asm_id</c>, none for anyone else (a
/// minister, a rapporteur from outside the Seimas), who has <paramref name="Role"/>, their post as given.
/// </summary>
internal sealed record ParsedSpeech(long Id, long AgendaItemId, long? PersonId, string Name, string? Role, DateTimeOffset? From, DateTimeOffset? To);

/// <summary>A vote as listed in an item's proceedings.</summary>
/// <param name="GroupId">The group of items (<c>kl_gr_id</c>) it was listed under, if any: the vote is on each of its items' bills.</param>
internal sealed record ParsedVoteReference(
    long VoteId, long AgendaItemId, DateTimeOffset HeldAt, string Wording, bool IsConsensus, string? Stage, long? GroupId = null);

/// <summary>
/// A group of agenda items voted on together (design 7.2): the agenda numbers its own discussion lists in <c>nr</c>, in its
/// order and as <see cref="SeimasParsers.AgendaNumber"/> writes them, and the items of the proceedings that name the group.
/// </summary>
internal sealed record ParsedItemGroup(long Id, IReadOnlyList<string> AgendaNumbers, IReadOnlyList<long> ItemIds);

internal sealed record ParsedVoteResult(long VoteId, VoteTotals Totals, string? OfficialNote, IReadOnlyList<ParsedBallot> Ballots);

/// <summary>Official totals; each may be missing.</summary>
internal sealed record VoteTotals(int? For, int? Against, int? Abstain, int? Voted, int? Seats);

/// <summary>
/// A Seimas bill among the day's TAIS projects: its number without the revision, its title and e-seimas link as TAIS gives them,
/// and how it ended when its status says so.
/// </summary>
internal sealed record ParsedProject(string BillNumber, string? Title, string? Url, StatedOutcome? Outcome)
{
    /// <summary>The day the bill's first text was registered; null when its chronology names none.</summary>
    public DateOnly? RegisteredOn { get; init; }

    /// <summary>Who prepared the bill's first text, with commas between; null when the answer has only a later revision, or names nobody.</summary>
    public string? PreparedBy { get; init; }
}

/// <summary>A main committee's conclusion TAIS links to a Seimas bill (design 8.32.3): the e-seimas document id and the bill's number without the revision.</summary>
internal sealed record ParsedConclusionLink(string DocumentId, string BillNumber);

/// <param name="PersonId"><c>asmens_id</c> on the per-MP row: assumed, so the import also matches by name when it is missing.</param>
internal sealed record ParsedBallot(long? PersonId, string FirstName, string LastName, string? FactionLabel, BallotChoice Choice);

/// <summary>
/// A committee's or commission's sitting as the open data lists it (<c>p2b.ad_seimo_kk_posedziai</c>, design 8.32.1): its
/// identifier, the term and the unit (<c>padalinio_id</c>, the body's identifier) it is listed under, its title, start and room.
/// </summary>
internal sealed record ParsedCommitteeSitting(long Id, int TermId, long UnitId, string Title, DateTimeOffset StartsAt, string? Room, string? Place);

/// <summary>
/// One item of a committee sitting's agenda (<c>p2b.ad_seimo_kk_pos_darb</c>, design 8.32.2): its number in the agenda, the
/// project number as given (a bill's with its revision, an EU document's, a control question's, or none), the title, the stage
/// as given, whether the committee is the main one, and the planned end. The staff the item names are never read.
/// </summary>
internal sealed record ParsedCommitteeAgendaItem(int Position, string? Number, string Title, string? Stage, bool Main, DateTimeOffset? Ends);

/// <summary>A committee sitting's agenda: the sitting it says it is for (null when the answer holds no agenda), and its items.</summary>
internal sealed record ParsedCommitteeAgenda(long? SittingId, IReadOnlyList<ParsedCommitteeAgendaItem> Items);
