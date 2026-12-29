// The codes of the public parliament API (design 7.3, 7.4): lower-case English words, stable for the API; the Parliament
// module maps its enums to these.
namespace Lt2.Vocabulary;

/// <summary>The kind of a Seimas body.</summary>
public static class BodyKinds
{
    public const string Faction = "faction";
    public const string Committee = "committee";
    public const string Commission = "commission";
    public const string Group = "group";
    public const string Other = "other";
}

/// <summary>The kind of a vote (design 7.2): what the rules over its wording found, or what a moderator corrected it to.</summary>
public static class VoteKinds
{
    /// <summary>The result of a bill's stage (presentation, consideration or adoption).</summary>
    public const string StageResult = "stage-result";

    public const string Amendment = "amendment";
    public const string Procedural = "procedural";

    /// <summary>What the rules cannot classify.</summary>
    public const string Other = "other";

    /// <summary>Every kind, in the order a moderator's form offers them (design 7.2).</summary>
    public static readonly IReadOnlyList<string> All = [StageResult, Amendment, Procedural, Other];
}

/// <summary>The stages of a bill in the Seimas, in their order; a planned date names one too (design 8.4).</summary>
public static class BillStages
{
    public const string Presentation = "presentation";
    public const string Consideration = "consideration";
    public const string Adoption = "adoption";

    public static readonly IReadOnlyList<string> All = [Presentation, Consideration, Adoption];
}

/// <summary>
/// Why a line of an entered agenda is refused (design 8.4, "Entering a day's agenda"): a line is <c>number | stage | title</c>,
/// and nothing of the day is applied while any line is refused.
/// </summary>
public static class AgendaEntryRefusals
{
    /// <summary>Not exactly three fields separated by <c>|</c>.</summary>
    public const string Fields = "fields";

    /// <summary>No bill's registration number in the first field.</summary>
    public const string Number = "number";

    public const string TitleEmpty = "title-empty";

    /// <summary>Longer than the rule's limit (2 000 characters).</summary>
    public const string TitleTooLong = "title-too-long";

    public static readonly IReadOnlyList<string> All = [Fields, Number, TitleEmpty, TitleTooLong];
}

/// <summary>What saving an entered day does to a bill listed on it (design 8.4); a bill taken off the day is listed apart.</summary>
public static class AgendaEntryChanges
{
    public const string Added = "added";
    public const string StageChanged = "stage-changed";
    public const string Unchanged = "unchanged";

    public static readonly IReadOnlyList<string> All = [Added, StageChanged, Unchanged];
}

/// <summary>An MP's choice in a vote. Not a member's side: a ballot may also abstain or be missing.</summary>
public static class BallotChoices
{
    public const string For = "for";
    public const string Against = "against";
    public const string Abstain = "abstain";
    public const string DidNotVote = "did-not-vote";
}

/// <summary>How a faction voted in one vote (design 7.3): its members' majority, a free vote, or nobody voting.</summary>
public static class FactionPositions
{
    public const string For = "for";
    public const string Against = "against";
    public const string Abstain = "abstain";
    public const string Free = "free";
    public const string NobodyVoted = "nobody-voted";
}

/// <summary>The three values of the Seimas's majority of those who voted (design 8.26.2), as the API carries them.</summary>
public static class SeimasMajorities
{
    /// <summary>The votes for are more than half of for, against and abstain; or a consensus.</summary>
    public const string For = "for";

    /// <summary>The votes against are more than half of for, against and abstain.</summary>
    public const string Against = "against";

    /// <summary>Neither side has more than half of those who voted.</summary>
    public const string None = "none";
}

/// <summary>Design 8.29.2: the side the chair gave a speaker the floor for ("dėl motyvų už / prieš"), as the stenogram says.</summary>
public static class DebateMotives
{
    public const string For = "for";
    public const string Against = "against";

    public static readonly IReadOnlyList<string> All = [For, Against];
}

/// <summary>
/// Design 8.29.1 and 8.29.2: the key of a speaker in a debate. An MP's is <c>mp:{asm_id}</c>; anyone else's, and that of someone who
/// answered but whom the open data does not list, is this prefix and the name.
/// </summary>
public static class DebateSpeakerKeys
{
    public const string NamePrefix = "name:";

    /// <summary>The key of someone known by name only: trimmed, inner spaces single.</summary>
    public static string OfName(string? name) =>
        NamePrefix + string.Join(' ', (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}

/// <summary>Design 8.29.3: the column a speaker's card stands in on the vote's page.</summary>
public static class DebateColumns
{
    public const string For = "for";
    public const string Against = "against";

    /// <summary>"Pristatė", above the two sides (owner, 2026-12-29).</summary>
    public const string Presenter = "presenter";

    /// <summary>"Kiti kalbėtojai", under the two sides.</summary>
    public const string Other = "other";
}

/// <summary>
/// Design 8.29.3: what the line above a speaker's name says, which is where the column came from: the motive the stenogram
/// records, the MP's ballot (for, against, abstained, did not vote), the post of someone who is not an MP, or nothing (an MP
/// at a vote without ballots).
/// </summary>
public static class DebatePlaceBases
{
    public const string Motive = "motive";
    public const string Ballot = "ballot";
    public const string Role = "role";
    public const string None = "none";
}

/// <summary>A main committee's decision in its conclusion on a bill (design 8.32.3).</summary>
public static class CommitteeDecisions
{
    /// <summary>"Pritarti": to the bill as presented or as the committee improved it.</summary>
    public const string Approve = "approve";

    /// <summary>"Grąžinti tobulinti": back to the initiators.</summary>
    public const string Return = "return";

    /// <summary>"Atmesti".</summary>
    public const string Reject = "reject";

    public static readonly IReadOnlyList<string> All = [Approve, Return, Reject];
}
