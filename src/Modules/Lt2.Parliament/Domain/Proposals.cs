using System.Globalization;
using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Debates;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Domain;

/// <summary>
/// <c>parliament.bill_proposal</c> (design 5.1, 7.2): a proposal made to a bill, from data.gov.lt's dataset of proposals to
/// draft acts: one document made to one bill. Never deleted: a proposal the source stops listing is gone (<see cref="GoneAt"/>)
/// and comes back as itself, with its description, what a moderator decided on it and the support it was given.
/// </summary>
internal sealed class BillProposal
{
    /// <summary>The dataset's row id (<c>_id</c>), unless <see cref="SourceId"/> has it.</summary>
    public Guid Id { get; set; }

    /// <summary>
    /// The dataset's row id when it is not <see cref="Id"/>: the source gave the same proposal another id, or moved a row to
    /// another bill or document, which is another proposal here (<see cref="ProposalRules.Match"/>). Null: they are the same.
    /// </summary>
    public Guid? SourceId { get; set; }

    public Guid BillId { get; set; }

    /// <summary>The project's number and revision the proposal is made to, as the source writes it (<c>XVP-0412(2)</c>).</summary>
    public string Revision { get; set; } = "";

    public DateOnly RegisteredOn { get; set; }

    /// <summary>The proposal's document on e-seimas.</summary>
    public string Url { get; set; } = "";

    /// <summary>The title says it was withdrawn ("(atsiimtas)").</summary>
    public bool Withdrawn { get; set; }

    /// <summary>When the import first saw it withdrawn, for its supporters' email (design 8.33.8); null while it is not.</summary>
    public DateTimeOffset? WithdrawnAt { get; set; }

    /// <summary>When the import first stored it, for the email to the bill's followers (design 8.33.9); null for one stored before this was kept.</summary>
    public DateTimeOffset? ListedAt { get; set; }

    /// <summary>The institution or organisation that sent it, for a proposal from outside the Seimas; null for MPs' proposals.</summary>
    public string? Institution { get; set; }

    /// <summary>When the source stopped listing it, or made its row another proposal; null while it is listed. Shown nowhere then.</summary>
    public DateTimeOffset? GoneAt { get; set; }
}

/// <summary><c>parliament.bill_proposal_author</c>: one MP who made a proposal, in the source's order.</summary>
internal sealed class BillProposalAuthor
{
    public Guid ProposalId { get; set; }

    /// <summary>The author's place in the source's list, 1 first.</summary>
    public int Position { get; set; }

    /// <summary>The name as the source writes it, "Seimo narys"/"Seimo narė" dropped.</summary>
    public string Name { get; set; } = "";

    /// <summary>The MP the name matches among the term's MPs; null when none matches.</summary>
    public Guid? PersonId { get; set; }
}

/// <summary>
/// <c>parliament.proposal_description</c> (design 5.1, 8.33.3): a proposal's short title and what it would change, made from its
/// e-seimas document by the server's AI or written by a moderator. None: the proposal cannot be supported.
/// </summary>
internal sealed class ProposalDescription
{
    public Guid ProposalId { get; set; }

    public string Title { get; set; } = "";

    public string Text { get; set; } = "";

    /// <summary><c>ai</c> or <c>moderator</c> (<see cref="DescriptionSources"/>).</summary>
    public string Source { get; set; } = "";

    /// <summary>When the text shown was written.</summary>
    public DateTimeOffset WrittenAt { get; set; }

    /// <summary>When the proposal first had a description; a correction keeps it (design 8.33.5).</summary>
    public DateTimeOffset FirstWrittenAt { get; set; }
}

/// <summary>
/// <c>parliament.proposal_attempt</c> (design 5.1, 8.33.3): the server's last try at a proposal's description, or that a moderator
/// removed or wrote it (never tried again). The provider's asks a Vilnius day are counted from it. No text is kept.
/// </summary>
internal sealed class ProposalAttempt
{
    public Guid ProposalId { get; set; }

    /// <summary>When the try was made: of one that asked the provider, on the day the ask counts towards. It tells one try from the next.</summary>
    public DateTimeOffset TriedAt { get; set; }

    /// <summary>One of <see cref="ProposalAttemptOutcomes"/>.</summary>
    public string Outcome { get; set; } = "";

    public bool AskedProvider { get; set; }

    /// <summary>When it may be tried again; null: not again.</summary>
    public DateTimeOffset? NextAt { get; set; }

    /// <summary>How many times a moderator wrote or removed the description: an answer asked for before the last of them is not stored.</summary>
    public int ModeratorChanges { get; set; }
}

/// <summary>How a try at a proposal's description ended (<see cref="ProposalAttempt.Outcome"/>).</summary>
internal static class ProposalAttemptOutcomes
{
    public const string Saved = "saved";

    /// <summary>The document does not say what would change.</summary>
    public const string NotEnough = "not-enough";

    /// <summary>The proposal's address is of no e-seimas document.</summary>
    public const string NoText = "no-text";

    /// <summary>e-seimas did not give the document.</summary>
    public const string NotFetched = "not-fetched";

    public const string TooLong = "too-long";

    /// <summary>The provider refused, failed or answered in another form.</summary>
    public const string Failed = "failed";

    /// <summary>A moderator wrote or removed the description.</summary>
    public const string Moderator = "moderator";
}

/// <summary>A proposal as the rule on which are described next sees it (design 8.33.3).</summary>
/// <param name="BroadInterest">Its bill is marked "Aktualus" (design 8.13.4).</param>
internal sealed record ProposalToDescribe(Guid Id, Guid BillId, DateOnly RegisteredOn, DateOnly? PlannedOn, bool BroadInterest = false);

/// <summary>
/// Design 8.33.3 as pure functions: which open proposals are described next, what may be stored, and the reading of the AI's
/// answer (<c>Ai/proposal-description.prompt.md</c>).
/// </summary>
internal static partial class ProposalDescriptionRules
{
    public const int TitleMaxLength = 90;

    public const int TextMaxLength = 400;

    /// <summary>Proposals the provider is asked about in one run.</summary>
    public const int PerRun = 20;

    /// <summary>The newest open proposals of one bill that are described; the older ones of a bill with hundreds are not.</summary>
    public const int PerBill = 50;

    /// <summary>A longer document is not sent, and not cut.</summary>
    public const int DocumentMaxLength = 60_000;

    /// <summary>The prompt's sentence for a document that does not say what would change.</summary>
    public const string NotEnoughAnswer = "Iš pateikto teksto neaišku, ką pasiūlymas keistų.";

    /// <summary>
    /// The order they are described in: at most <see cref="PerBill"/> of a bill's newest, the bills marked "Aktualus"
    /// first, in each group those planned soonest first, then the newest proposals.
    /// </summary>
    public static IReadOnlyList<ProposalToDescribe> Order(IEnumerable<ProposalToDescribe> open) =>
        open.GroupBy(p => p.BillId)
            .SelectMany(g => g.OrderByDescending(p => p.RegisteredOn).ThenBy(p => p.Id).Take(PerBill))
            .OrderByDescending(p => p.BroadInterest)
            .ThenBy(p => p.PlannedOn ?? DateOnly.MaxValue)
            .ThenByDescending(p => p.RegisteredOn)
            .ThenBy(p => p.Id)
            .ToList();

    /// <summary>
    /// When a proposal may be tried again after a try that ended so (null: not again). A document e-seimas did not give is asked
    /// for again at the next run, and after a day when the try before (<paramref name="previous"/>) ended so too: its outages are
    /// often minutes long, and a document it never gives must not take a place in every run.
    /// </summary>
    public static DateTimeOffset? NextAt(string outcome, string? previous, DateTimeOffset now) => outcome switch
    {
        ProposalAttemptOutcomes.NotFetched when previous != ProposalAttemptOutcomes.NotFetched => now,
        ProposalAttemptOutcomes.Saved or ProposalAttemptOutcomes.Moderator or ProposalAttemptOutcomes.TooLong => null,
        ProposalAttemptOutcomes.NotEnough => now.AddDays(7),
        _ => now.AddDays(1),
    };

    /// <summary>The error code of a title or a text that may not be stored, or null.</summary>
    public static string? Check(string title, string text) =>
        title.Length is 0 or > TitleMaxLength || title.Contains('\n', StringComparison.Ordinal) ? "proposal-title.invalid"
        : text.Length is 0 or > TextMaxLength ? "proposal-text.invalid"
        : null;

    /// <summary>
    /// The answer read: a title on the first line, an empty line, the text in one paragraph; or that the document was not enough,
    /// also when that sentence stands in place of the title or in the text. Anything else is neither: nothing is cut or guessed.
    /// </summary>
    public static (string? Title, string? Text, bool NotEnough) Read(string? answer)
    {
        var whole = (answer ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        if (Breaks().Replace(whole, " ").Contains(NotEnoughAnswer.TrimEnd('.'), StringComparison.OrdinalIgnoreCase))
        {
            return (null, null, true);
        }

        var parts = whole.Split('\n', 2);
        if (parts.Length < 2)
        {
            return (null, null, false);
        }

        var title = parts[0].Trim();
        title = title.EndsWith('.') ? title[..^1].TrimEnd() : title;
        var body = parts[1].Trim();
        var text = Breaks().Replace(body, " ");
        return !parts[1].StartsWith('\n') || EmptyLine().IsMatch(body) || Check(title, text) is not null ? (null, null, false) : (title, text, false);
    }

    [GeneratedRegex(@"\n[^\S\n]*\n", RegexOptions.CultureInvariant)]
    private static partial Regex EmptyLine();

    [GeneratedRegex(@"\s*\n\s*", RegexOptions.CultureInvariant)]
    private static partial Regex Breaks();
}

/// <summary>
/// Design 7.2 (owner, 2026-12-14): how a row of data.gov.lt's proposals to draft acts is read. Pure; the import applies it.
/// </summary>
internal static partial class ProposalRules
{
    public const int UrlMaxLength = 500;

    public const int RevisionMaxLength = 40;

    public const int NameMaxLength = 200;

    public const int InstitutionMaxLength = 300;

    /// <summary>The Seimas as the source names it: its own proposals are the MPs', not an institution's.</summary>
    public const string Seimas = "Lietuvos Respublikos Seimas";

    /// <summary>What the source writes in place of a private person's name.</summary>
    public const string Censored = "CENZŪRUOTA";

    private static readonly CultureInfo Lithuanian = CultureInfo.GetCultureInfo("lt-LT");

    [GeneratedRegex(@"^\s*Seimo\s+nar(?:ys|ė)\s+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex MpPrefix();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\(\s*atsiimt(?:as|i)\s*\)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WithdrawnMark();

    /// <summary>
    /// Which stored proposal each listed row is (design 7.2), or null for one not seen before. A proposal is a document made to a
    /// bill: a row is the stored one with its id only when bill and document agree, and one whose id is new is the stored one with
    /// the same bill and document, when exactly one stored and one listed row are left with them.
    /// </summary>
    public static IReadOnlyList<BillProposal?> Match(IReadOnlyCollection<BillProposal> stored, IReadOnlyList<(Guid SourceId, Guid BillId, string Url)> listed)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(listed);
        static (Guid Bill, string Document) Key(Guid bill, string url) => (bill, (StenogramParts.DocumentId(url) ?? url).ToUpperInvariant());

        var bySource = stored.ToLookup(p => p.SourceId ?? p.Id);
        var matched = listed.Select(l => bySource[l.SourceId].FirstOrDefault(p => Key(p.BillId, p.Url) == Key(l.BillId, l.Url))).ToArray();
        var taken = matched.OfType<BillProposal>().ToHashSet();
        var storedLeft = stored.Where(p => !taken.Contains(p)).ToLookup(p => Key(p.BillId, p.Url));
        foreach (var left in Enumerable.Range(0, listed.Count).Where(i => matched[i] is null).ToLookup(i => Key(listed[i].BillId, listed[i].Url)))
        {
            if (left.Count() == 1 && storedLeft[left.Key].Take(2).ToList() is [var only])
            {
                matched[left.Single()] = only;
            }
        }

        return matched;
    }

    /// <summary>
    /// Whether a proposal is still open for support (design 8.33.2; owner, 2026-12-23): not withdrawn, the bill not ended (voted on
    /// at Priėmimas, adopted, or rejected with nothing after it), and not known to be settled for good
    /// (<see cref="ProposalVoteRules.Settles"/>). Any other stays open until the bill's final vote.
    /// </summary>
    public static bool IsOpen(bool withdrawn, bool billEnded, bool settled) => !withdrawn && !billEnded && !settled;

    /// <summary>
    /// Whether a title is a proposal's: it starts with "Pasiūlymas" or "Pasiūlymai" in any case. The dataset also holds other
    /// documents (a conclusion, "IŠVADA dėl …"), which are not shown.
    /// </summary>
    public static bool IsProposal(string? title) =>
        title is not null && title.TrimStart().StartsWith("pasiūlym", true, Lithuanian);

    /// <summary>Whether the title says the proposal was withdrawn: "(atsiimtas)".</summary>
    public static bool IsWithdrawn(string title) => WithdrawnMark().IsMatch(title);

    /// <summary>
    /// The MPs' names in <c>seimo_narys</c>: comma-separated "Seimo narys Vardas Pavardė" or "Seimo narė …", the prefix
    /// dropped and white space made single; none for an empty value or the source's "CENZŪRUOTA" (a private person, never kept).
    /// </summary>
    public static IReadOnlyList<string> Authors(string? mps)
    {
        if (string.IsNullOrWhiteSpace(mps))
        {
            return [];
        }

        var names = new List<string>();
        foreach (var part in mps.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = Spaces().Replace(MpPrefix().Replace(part, ""), " ").Trim();
            if (name.Length == 0 || string.Equals(name, Censored, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            names.Add(name.Length > NameMaxLength ? name[..NameMaxLength] : name);
        }

        return names;
    }

    /// <summary>
    /// Who sent a proposal from outside the Seimas: <c>parengusi_inst</c>, when the proposal has no MP among its authors and
    /// the institution is not the Seimas; otherwise null.
    /// </summary>
    public static string? Institution(string? institution, IReadOnlyList<string> authors)
    {
        if (authors.Count > 0 || string.IsNullOrWhiteSpace(institution))
        {
            return null;
        }

        var name = Spaces().Replace(institution, " ").Trim();
        if (string.Equals(name, Seimas, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return name.Length > InstitutionMaxLength ? name[..InstitutionMaxLength] : name;
    }

    /// <summary>The bill a proposal is made to: <c>reg_nr</c> as a whole registration number, its revision dropped; null for another institution's project.</summary>
    public static string? Bill(string? revision) =>
        revision is null ? null : BillNumbers.Whole(revision)?.Number;

    /// <summary>The key an MP's name is matched by among the term's MPs: lower case (Lithuanian), single spaces.</summary>
    public static string NameKey(string name) => Spaces().Replace(name.Trim(), " ").ToLower(Lithuanian);
}
