using System.Globalization;
using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Domain;

/// <summary>
/// <c>parliament.bill_proposal</c> (design 5.1, 7.2): a proposal made to a bill, from data.gov.lt's dataset of proposals to
/// draft acts. Keyed by the dataset's own row id; deleted when the source stops listing it.
/// </summary>
internal sealed class BillProposal
{
    /// <summary>The dataset's row id (<c>_id</c>).</summary>
    public Guid Id { get; set; }

    public Guid BillId { get; set; }

    /// <summary>The project's number and revision the proposal is made to, as the source writes it (<c>XVP-0412(2)</c>).</summary>
    public string Revision { get; set; } = "";

    public DateOnly RegisteredOn { get; set; }

    /// <summary>The proposal's document on e-seimas.</summary>
    public string Url { get; set; } = "";

    /// <summary>The title says it was withdrawn ("(atsiimtas)").</summary>
    public bool Withdrawn { get; set; }

    /// <summary>The institution or organisation that sent it, for a proposal from outside the Seimas; null for MPs' proposals.</summary>
    public string? Institution { get; set; }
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
