using Lt2.SharedKernel;

namespace Lt2.Parliament.Import.Parsing;

/// <summary>How an MP voted, as the per-MP row says.</summary>
internal enum BallotChoice
{
    DidNotVote = 0,
    For = 1,
    Against = 2,
    Abstain = 3,
}

/// <summary>Design 5.1: what a vote decided.</summary>
internal enum VoteKind
{
    Other = 0,
    StageResult = 1,
    Amendment = 2,
    Procedural = 3,
}

/// <summary>The stages of a bill in the Seimas.</summary>
internal enum BillStage
{
    Presentation = 1,
    Consideration = 2,
    Adoption = 3,
}

/// <summary>Design 5.1: the kinds of Seimas bodies.</summary>
internal enum BodyKind
{
    Other = 0,
    Faction = 1,
    Committee = 2,
    Commission = 3,
    Group = 4,
}

/// <summary>
/// Reading rules over Seimas text: ballot values, consensus, vote classification, body kinds. All are assumptions about
/// wording (register) and must be re-tested against recorded items (design 7.2); a moderator's correction of a
/// classification wins over <see cref="Classify"/> (<see cref="Domain.VoteClassification"/>).
/// </summary>
internal static partial class VoteRules
{
    /// <summary><c>kaip_balsavo</c>: "Už", "Prieš", "Susilaikė"; empty means the MP did not vote. Anything else is kept as
    /// "did not vote" rather than guessed.</summary>
    public static BallotChoice Choice(string? value) => Normalise(value) switch
    {
        "už" => BallotChoice.For,
        "prieš" => BallotChoice.Against,
        "susilaikė" => BallotChoice.Abstain,
        _ => BallotChoice.DidNotVote,
    };

    /// <summary>
    /// The standing disclaimer lrs.lt puts in <c>komentaras</c> on every vote result, whether or not the per-MP rows add
    /// up to the totals (design 7.2). On its own it says nothing about the vote it is on.
    /// </summary>
    public const string StandingDisclaimer =
        "Elektroninėmis priemonėmis gauti individualūs balsavimo rezultatai neatitinka protokole įrašytų suminių rezultatų";

    /// <summary>The note beside a result whose per-MP rows do not add up to its totals: lrs.lt's own sentence.</summary>
    public const string MismatchNote = StandingDisclaimer + ".";

    /// <summary>
    /// Design 7.2: the note beside a result. When the per-MP rows do not add up to the totals (<see cref="RowsAddUp"/>),
    /// <see cref="MismatchNote"/>, followed by any other note of the Seimas; otherwise the Seimas's note without its
    /// standing disclaimer (<see cref="OfficialNote(string?)"/>), or null.
    /// </summary>
    public static string? OfficialNote(string? komentaras, VoteTotals totals, IReadOnlyCollection<BallotChoice> rows)
    {
        var own = OfficialNote(komentaras);
        return RowsAddUp(totals, rows) ? own
            : own is null ? MismatchNote
            : MismatchNote + " " + own;
    }

    /// <summary>
    /// Design 7.2: whether lrs.lt's per-MP rows add up to its totals: the rows marked for, against and abstained, counted,
    /// equal the three totals. Nothing to compare (no rows, as for a decision by consensus, or a total missing) adds up.
    /// </summary>
    public static bool RowsAddUp(VoteTotals totals, IReadOnlyCollection<BallotChoice> rows)
    {
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0 || totals is not { For: { } @for, Against: { } against, Abstain: { } abstain })
        {
            return true;
        }

        return rows.Count(r => r == BallotChoice.For) == @for
            && rows.Count(r => r == BallotChoice.Against) == against
            && rows.Count(r => r == BallotChoice.Abstain) == abstain;
    }

    /// <summary>Design 7.2: the Seimas's note on a result; null when empty or when it is only the
    /// <see cref="StandingDisclaimer"/> (case, surrounding spaces and a closing full stop ignored).</summary>
    public static string? OfficialNote(string? komentaras)
    {
        var note = komentaras?.Trim();
        if (string.IsNullOrEmpty(note))
        {
            return null;
        }

        return Normalise(note.TrimEnd('.')) == Normalise(StandingDisclaimer) ? null : note;
    }

    /// <summary>Approved by consensus ("Pritarta bendru sutarimu"): no per-MP votes exist.</summary>
    public static bool IsConsensus(string? type, string? wording) =>
        Normalise(type).Contains("bendru sutarimu", StringComparison.Ordinal)
        || Normalise(wording).Contains("bendru sutarimu", StringComparison.Ordinal);

    /// <summary>
    /// The agenda's stage text ("Pateikimas", "Svarstymas", "Priėmimas"), or null. A repeated stage is still that stage: the
    /// second consideration of a budget ("II svarstymas") or a repeated one ("Pakartotinis svarstymas") is consideration.
    /// </summary>
    public static BillStage? Stage(string? text)
    {
        var s = RepeatedStage().Replace(Normalise(text), "");
        return s.StartsWith("pateikim", StringComparison.Ordinal) ? BillStage.Presentation
            : s.StartsWith("svarstym", StringComparison.Ordinal) ? BillStage.Consideration
            : s.StartsWith("priėmim", StringComparison.Ordinal) ? BillStage.Adoption
            : null;
    }

    /// <summary>The Seimas's outcome in the wording is "Sprendimas nepriimtas", whatever the motion.</summary>
    public static bool IsNoDecision(string? wording)
    {
        var w = Normalise(wording);
        return w == "sprendimas nepriimtas" || w.StartsWith("sprendimas nepriimtas – ", StringComparison.Ordinal);
    }

    /// <summary>
    /// "Sprendimas nepriimtas" on a motion to adopt: "Sprendimas nepriimtas – dėl šio įstatymo priėmimo", a resolution's with
    /// "be pataisų" after it.
    /// </summary>
    public static bool IsNoDecisionOnAdoption(string? wording) =>
        IsNoDecision(wording)
        && (Normalise(wording).EndsWith(" priėmimo", StringComparison.Ordinal) || Normalise(wording).EndsWith(" priėmimo be pataisų", StringComparison.Ordinal));

    /// <summary>
    /// An approved proposal to adopt the whole act, as the open data words the adoption of a law the President returned
    /// ("dėl pasiūlymo priimti grąžintą įstatymą be pakeitimų") and of a resolution ("dėl pasiūlymo priimti šią Seimo rezoliuciją
    /// be pataisų"). Not a protocol resolution's, which the Seimas may adopt beside a bill that goes on.
    /// </summary>
    [System.Text.RegularExpressions.GeneratedRegex(
        @"^(?:dėl pasiūlymo|už pasiūlymą|pasiūlymui) priimti (?:šį |šią )?(?:seimo )?(?:(?:visą )?grąžintą įstatymą|įstatymą|rezoliuciją|nutarimą)(?: |$)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex AdoptionProposal();

    /// <summary>
    /// Design 7.2: a rule set over the wording marks the stage results; what the rules cannot classify is "other" and has
    /// no stage. A plain approval ("Pritarti", "Pritarta bendru sutarimu") of an item at a known stage is that stage's
    /// result. "Sprendimas nepriimtas" is "other", unless the vote's <paramref name="totals"/> show the adoption
    /// (<see cref="AnalyticsRules.IsAdoptionWordedAsNoDecision"/>); without them, before the result is read, it is "other".
    /// Or unless e-seimas's status says that the vote adopted the bill (<paramref name="adoptedByStatus"/>,
    /// <see cref="BillOutcomeRules.AdoptingVote"/>), whatever the numbers.
    /// </summary>
    public static (VoteKind Kind, BillStage? Stage) Classify(string? wording, BillStage? itemStage, VoteTotals? totals, bool adoptedByStatus = false)
    {
        var w = Normalise(wording);
        var separator = w.IndexOf(" – ", StringComparison.Ordinal);
        var outcome = separator >= 0 ? w[..separator] : w;
        if (IsNoDecision(wording))
        {
            return adoptedByStatus || AnalyticsRules.IsAdoptionWordedAsNoDecision(wording, totals?.For, totals?.Against, totals?.Abstain)
                ? (VoteKind.StageResult, BillStage.Adoption)
                : (VoteKind.Other, null);
        }

        if (separator >= 0 && outcome is "pritarta" or "nepritarta" or "pritarta bendru sutarimu")
        {
            w = w[(separator + 3)..];
        }

        if (outcome.StartsWith("pritarta", StringComparison.Ordinal) && AdoptionProposal().IsMatch(w))
        {
            return (VoteKind.StageResult, BillStage.Adoption);
        }

        if (w.Contains("darbotvarkė", StringComparison.Ordinal))
        {
            return (VoteKind.Procedural, null);
        }

        if (w.Contains("pasiūlym", StringComparison.Ordinal) || w.Contains("pataisos", StringComparison.Ordinal))
        {
            return (VoteKind.Amendment, itemStage);
        }

        if (w.Contains("po pateikimo", StringComparison.Ordinal))
        {
            return (VoteKind.StageResult, BillStage.Presentation);
        }

        if (w.Contains("po svarstymo", StringComparison.Ordinal))
        {
            return (VoteKind.StageResult, BillStage.Consideration);
        }

        if (w.Contains("priimti", StringComparison.Ordinal) || w.Contains("priimtas", StringComparison.Ordinal) || w.Contains("priėmim", StringComparison.Ordinal))
        {
            return (VoteKind.StageResult, BillStage.Adoption);
        }

        if (itemStage is not null && w.StartsWith("pritar", StringComparison.Ordinal))
        {
            return (VoteKind.StageResult, itemStage);
        }

        return (VoteKind.Other, null);
    }

    /// <summary>The kind of a body from its name: "…frakcija", "…komitetas", "…komisija", "…grupė" (assumed: no kind
    /// field is known). The mixed group of MPs is a group, not a faction.</summary>
    public static BodyKind Body(string name)
    {
        var n = Normalise(name);
        return n.Contains("frakcij", StringComparison.Ordinal) ? BodyKind.Faction
            : n.Contains("komitet", StringComparison.Ordinal) ? BodyKind.Committee
            : n.Contains("komisij", StringComparison.Ordinal) ? BodyKind.Commission
            : n.Contains("grupė", StringComparison.Ordinal) ? BodyKind.Group
            : BodyKind.Other;
    }

    /// <summary>What may stand before a stage's name: a Roman ordinal ("II svarstymas") or "pakartotinis".</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:[ivx]+\.?|pakartotin\w*)\s+", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex RepeatedStage();

    private static string Normalise(string? text) =>
        (text ?? "").Trim().ToLower(System.Globalization.CultureInfo.GetCultureInfo("lt-LT"));
}
