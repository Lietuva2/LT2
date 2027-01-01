using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Statistics;

namespace Lt2.Parliament.Domain;

// Design 5.1, schema "parliament". Seimas identifiers are the keys of what the Seimas numbers (terms, sessions,
// sittings, agenda items, votes); our own rows (people, bodies, bills) have UUID v7 keys and a unique Seimas key.

/// <summary>A Seimas term (<c>kadencijos_id</c>; 10 is 2024–2028).</summary>
internal sealed class Term
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public DateOnly From { get; set; }

    public DateOnly? To { get; set; }
}

internal sealed class Session
{
    public long Id { get; set; }

    public int TermId { get; set; }

    public string Name { get; set; } = "";

    public DateOnly From { get; set; }

    public DateOnly? To { get; set; }
}

internal sealed class Sitting
{
    public long Id { get; set; }

    public long SessionId { get; set; }

    public string? Number { get; set; }

    public string? Kind { get; set; }

    /// <summary>
    /// When the sitting started (<c>pradžia</c>); null while the Seimas has not started it (design 7.2). Everything that means
    /// "the sitting was held" reads this, never <see cref="PlannedStartsAt"/>.
    /// </summary>
    public DateTimeOffset? StartsAt { get; set; }

    public DateTimeOffset? EndsAt { get; set; }

    /// <summary>
    /// When its agenda plans it to start (<c>laikas_nuo</c> of the agenda's sitting): what dates a sitting that has not started
    /// (design 7.2, 8.4 "The approved agenda"). Kept when a later agenda answer gives none.
    /// </summary>
    public DateTimeOffset? PlannedStartsAt { get; set; }

    /// <summary>When its agenda plans it to end (<c>laikas_iki</c>).</summary>
    public DateTimeOffset? PlannedEndsAt { get; set; }

    /// <summary>
    /// Its stenogram's e-seimas address (<c>Stenograma/@stenogramos_nuoroda</c>), once published, usually the next working
    /// day; what the debate summaries are read from (design 8.29.4). Kept when a later answer gives none.
    /// </summary>
    public string? StenogramUrl { get; set; }
}

/// <summary>One person for life: <c>asmens_id</c> stays the same across terms.</summary>
internal sealed class Person
{
    public Guid Id { get; set; }

    public long SeimasPersonId { get; set; }

    public string FirstName { get; set; } = "";

    public string LastName { get; set; } = "";

    /// <summary>Public address part (<c>/p/jonas-petraitis</c>); set once, never changed.</summary>
    public string Slug { get; set; } = "";

    public string? Gender { get; set; }
}

/// <summary>A person's mandate in one term; <see cref="To"/> set means the mandate ended ("former MP").</summary>
internal sealed class Mandate
{
    public Guid Id { get; set; }

    public Guid PersonId { get; set; }

    public int TermId { get; set; }

    public DateOnly From { get; set; }

    public DateOnly? To { get; set; }

    public string? NominatingParty { get; set; }

    public string? ElectedHow { get; set; }

    public string? Constituency { get; set; }

    public int? TermsServed { get; set; }
}

/// <summary>A faction, committee, commission or group of one term.</summary>
internal sealed class Body
{
    public Guid Id { get; set; }

    public long SeimasId { get; set; }

    public int TermId { get; set; }

    public BodyKind Kind { get; set; }

    public string Name { get; set; } = "";

    public string Slug { get; set; } = "";
}

/// <summary>Membership with dates, so "faction at the time of the vote" can be answered.</summary>
internal sealed class Membership
{
    public Guid Id { get; set; }

    public Guid PersonId { get; set; }

    public Guid BodyId { get; set; }

    public string Role { get; set; } = "";

    public DateOnly From { get; set; }

    public DateOnly? To { get; set; }
}

/// <summary>Official contact from open data: public data about a public office.</summary>
internal sealed class Contact
{
    public Guid Id { get; set; }

    public Guid PersonId { get; set; }

    public string Kind { get; set; } = "";

    public string Value { get; set; } = "";
}

/// <summary>A bill, created from agenda items (<c>XVP-0412</c>). Enrichment from e-seimas comes later.</summary>
internal sealed class Bill
{
    public Guid Id { get; set; }

    public string Number { get; set; } = "";

    public string Title { get; set; } = "";

    public string? ESeimasUrl { get; set; }

    /// <summary>When the agenda last gave another version's address in place of <see cref="ESeimasUrl"/> (design 8.13.3); null while the first one stands.</summary>
    public DateTimeOffset? VersionChangedAt { get; set; }

    /// <summary>The day the bill's first text was registered, from its e-seimas chronology (design 7.2); null while not known.</summary>
    public DateOnly? RegisteredOn { get; set; }

    /// <summary>When its e-seimas page was last read, or tried, for <see cref="RegisteredOn"/>.</summary>
    public DateTimeOffset? RegistrationSoughtAt { get; set; }

    /// <summary>When its first text was read for who initiated it (<see cref="BillInitiator"/>); null while not known.</summary>
    public DateTimeOffset? InitiatorsReadAt { get; set; }

    /// <summary>When that was last tried, also in vain.</summary>
    public DateTimeOffset? InitiatorsSoughtAt { get; set; }

    /// <summary>The main committee: the committee of the bill's latest entered committee row or conclusion (design 8.32.2).</summary>
    public Guid? LeadCommitteeId { get; set; }

    /// <summary>When its main committee's conclusions were last looked up by its number (design 8.33.2); null when never.</summary>
    public DateTimeOffset? ConclusionsSoughtAt { get; set; }

    /// <summary>When that look-up was last tried, also in vain: the same as <see cref="ConclusionsSoughtAt"/> when it succeeded.</summary>
    public DateTimeOffset? ConclusionsTriedAt { get; set; }
}

internal sealed class AgendaItem
{
    public long Id { get; set; }

    public long SittingId { get; set; }

    public Guid? BillId { get; set; }

    public string? Number { get; set; }

    public string Title { get; set; } = "";

    /// <summary>The stage as the agenda states it ("Pateikimas").</summary>
    public string? Stage { get; set; }

    /// <summary>
    /// Its place in its sitting's latest agenda answer, 1 first (the answer's own order); null for an item only the proceedings
    /// know.
    /// </summary>
    public int? Position { get; set; }

    /// <summary>
    /// Whether the latest answer of its sitting's agenda lists it (design 7.2). An item the agenda stopped listing stays stored
    /// for its votes but is not on the agenda; an item only the proceedings know (a vote on an item absent from the agenda)
    /// never is.
    /// </summary>
    public bool Listed { get; set; }

    /// <summary>
    /// The e-seimas document of the bill its agenda last gave (design 8.13.3), by its id; null when the agenda never gave one: such an
    /// item says nothing of the bill's version.
    /// </summary>
    public string? BillDocumentId { get; set; }
}

/// <summary>A vote of an agenda item. Consensus votes have no ballots.</summary>
internal sealed class Vote
{
    public long Id { get; set; }

    public long AgendaItemId { get; set; }

    /// <summary>
    /// The vote's main bill (design 7.2): its agenda item's, or for a vote on a group of items the group's first. Every bill
    /// the vote is on, this one included, is a <see cref="VoteBill"/>; a reader asking for a bill's votes reads those.
    /// </summary>
    public Guid? BillId { get; set; }

    public DateTimeOffset HeldAt { get; set; }

    public string Wording { get; set; } = "";

    public string? Type { get; set; }

    /// <summary>
    /// The effective kind every reader uses (design 7.2): a moderator's correction when there is one, otherwise what
    /// <see cref="VoteRules.Classify"/> found. Written only through <see cref="VoteClassification.Effective"/>.
    /// </summary>
    public VoteKind Kind { get; set; }

    /// <summary>The effective stage, with <see cref="Kind"/>.</summary>
    public BillStage? Stage { get; set; }

    /// <summary>A moderator's correction of the kind (design 7.2); null while the rules' classification stands. Never
    /// touched by the import.</summary>
    public VoteKind? KindOverride { get; set; }

    /// <summary>The stage of the correction: chosen for a stage result, the agenda item's for an amendment, none otherwise.</summary>
    public BillStage? StageOverride { get; set; }

    public DateTimeOffset? OverriddenAt { get; set; }

    /// <summary>The moderator's account (design 6.9: a staff action keeps the id); never shown.</summary>
    public Guid? OverriddenBy { get; set; }

    /// <summary>The moderator's statement of the correction.</summary>
    public string? OverrideStatement { get; set; }

    public bool IsConsensus { get; set; }

    /// <summary>The per-MP results have been read (always false for a consensus vote).</summary>
    public bool HasResult { get; set; }

    public int? For { get; set; }

    public int? Against { get; set; }

    public int? Abstain { get; set; }

    public int? Voted { get; set; }

    public int? Seats { get; set; }

    /// <summary>
    /// e-seimas's status says that this vote adopted the bill though the open data words it "Sprendimas nepriimtas" (design
    /// 7.2, "How a bill ended"); the classification rules read it, and only <see cref="Infrastructure.BillOutcomeWrites"/> sets it.
    /// </summary>
    public bool AdoptedByStatus { get; set; }

    /// <summary>The numbers together, as the classification rules read them; all null until the result is read.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public VoteTotals Totals => new(For, Against, Abstain, Voted, Seats);

    /// <summary>The official comment, for example that per-MP votes do not match the protocol totals.</summary>
    public string? OfficialNote { get; set; }
}

/// <summary>
/// A bill a vote is on (design 7.2): one row for a vote on one item with a bill, one for each bill of a group of items voted
/// on together ("Klausimų grupė"), none for a vote without a bill.
/// </summary>
internal sealed class VoteBill
{
    public long VoteId { get; set; }

    public Guid BillId { get; set; }
}

/// <summary>One MP's vote. <see cref="FactionLabel"/> is the faction as the result states it at the time of the vote.</summary>
internal sealed class Ballot
{
    public long VoteId { get; set; }

    public Guid PersonId { get; set; }

    public string? FactionLabel { get; set; }

    /// <summary>The faction body the person belonged to on the day of the vote, from the memberships.</summary>
    public Guid? FactionId { get; set; }

    public BallotChoice Choice { get; set; }
}

/// <summary>Derived: a faction's position in one vote (design 5.1), by the faction label of the per-MP results.</summary>
internal sealed class FactionPositionRow
{
    public long VoteId { get; set; }

    public string FactionLabel { get; set; } = "";

    /// <summary>The faction body most of the label's MPs belonged to on the day; null if none could be resolved.</summary>
    public Guid? FactionId { get; set; }

    public FactionPosition Position { get; set; }

    public int For { get; set; }

    public int Against { get; set; }

    public int Abstain { get; set; }

    public int DidNotVote { get; set; }
}

/// <summary>Derived: the counts behind an MP's two statistics in one term (design 5.1), recomputed after each import that changed data.</summary>
internal sealed class MpStat
{
    public Guid PersonId { get; set; }

    public int TermId { get; set; }

    public int VotesHeld { get; set; }

    public int VotesTakenPart { get; set; }

    public int VotesWithFactionPosition { get; set; }

    public int VotedWithFaction { get; set; }

    public int FreeVotes { get; set; }

    public DateTimeOffset ComputedAt { get; set; }
}

internal sealed class ImportRun
{
    public Guid Id { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary><c>running</c>, <c>succeeded</c>, <c>failed</c>.</summary>
    public string Status { get; set; } = ImportStatuses.Running;

    /// <summary>The base address imported from.</summary>
    public string Source { get; set; } = "";

    /// <summary>At least one response of this run came from the stand-in.</summary>
    public bool Synthetic { get; set; }

    public int Requests { get; set; }

    /// <summary>Data rows added, changed or removed.</summary>
    public int Changes { get; set; }

    /// <summary>Answers that differed from the one last applied for their request, and so were applied (design 7.2);
    /// null for a run from before runs counted them.</summary>
    public int? ChangedAnswers { get; set; } = 0;

    public string? Error { get; set; }
}

/// <summary>
/// One thing an import run changed in the site's data (design 7.2, "What each run brought"), written in the transaction of
/// the change: its kind (<see cref="ImportChangeKinds"/>), what it is about (a sitting's or a vote's Seimas id, a bill's
/// number, a day as <c>yyyy-MM-dd</c>; none for a count) and how many rows. One run can hold several rows of one kind and
/// subject; a reader sums them.
/// </summary>
internal sealed class ImportChange
{
    public Guid Id { get; set; }

    public Guid ImportRunId { get; set; }

    public string Kind { get; set; } = "";

    public string? Subject { get; set; }

    public int Count { get; set; }
}

/// <summary>Every distinct response, compressed, so parsing can be re-run and any number traced to its source.</summary>
internal sealed class RawDocument
{
    public Guid Id { get; set; }

    /// <summary>Path and query relative to the base address, for example <c>p2b.ad_seimo_nariai?kadencijos_id=10</c>.</summary>
    public string Request { get; set; } = "";

    public string Service { get; set; } = "";

    public string Url { get; set; } = "";

    /// <summary>The answer's fingerprint (<see cref="Import.Client.SeimasAnswers.Fingerprint"/>): its SHA-256 without the
    /// second the open data made it.</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>The body as received, gzip-compressed.</summary>
    public byte[] Body { get; set; } = [];

    public bool Synthetic { get; set; }

    public Guid ImportRunId { get; set; }

    public DateTimeOffset FirstFetchedAt { get; set; }

    public DateTimeOffset LastFetchedAt { get; set; }
}

/// <summary>Where each request stands: what makes the import resumable and lets it skip what has not changed.</summary>
internal sealed class FetchState
{
    public string Request { get; set; } = "";

    public Guid RawDocumentId { get; set; }

    public DateTimeOffset FetchedAt { get; set; }

    /// <summary>When the stored response was parsed and applied; null if that has not happened yet.</summary>
    public DateTimeOffset? ParsedAt { get; set; }

    /// <summary>The parser version that applied it; a newer parser applies stored responses again.</summary>
    public int ParserVersion { get; set; }
}

/// <summary>
/// One speech on an agenda item (design 8.29.1), from the proceedings: <see cref="SeimasPersonId"/> is the MP's
/// <c>asm_id</c> (none for anyone else) and <see cref="PersonId"/> the MP when the import knows them; the name and the post
/// (<see cref="SpeakerRole"/>, for someone who is not an MP) as given.
/// </summary>
internal sealed class Speech
{
    public long Id { get; set; }

    public long AgendaItemId { get; set; }

    public long? SeimasPersonId { get; set; }

    public Guid? PersonId { get; set; }

    public string SpeakerName { get; set; } = "";

    public string? SpeakerRole { get; set; }

    public DateTimeOffset? StartsAt { get; set; }

    public DateTimeOffset? EndsAt { get; set; }
}

/// <summary>A debate's summaries as saved (design 8.29.2): one row per agenda item that has them.</summary>
internal sealed class Debate
{
    public long AgendaItemId { get; set; }

    public string? StenogramUrl { get; set; }

    /// <summary><c>ai</c>, <c>ai-draft</c> or <c>moderator</c> (<c>DescriptionSources</c>).</summary>
    public string Source { get; set; } = "";

    public DateTimeOffset WrittenAt { get; set; }

    public Guid? WrittenBy { get; set; }
}

/// <summary>One speaker's summary in a debate (design 8.29.2), by <see cref="Domain.DebateRules.SpeakerKey"/>.</summary>
internal sealed class DebateSpeaker
{
    public long AgendaItemId { get; set; }

    public string SpeakerKey { get; set; } = "";

    public string Text { get; set; } = "";

    /// <summary>The side the chair gave the floor for (<c>for</c>, <c>against</c>), none otherwise.</summary>
    public string? Motive { get; set; }

    /// <summary>What this speaker was answered (design 8.29.2, "The answer"), none when nobody answered; always with <see cref="RepliedBy"/>.</summary>
    public string? Reply { get; set; }

    /// <summary>Who answered: another speaker's key, or a <c>name:</c> key for someone the open data does not list.</summary>
    public string? RepliedBy { get; set; }
}
