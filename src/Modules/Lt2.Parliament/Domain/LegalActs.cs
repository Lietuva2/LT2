using System.Globalization;
using System.Text.RegularExpressions;

namespace Lt2.Parliament.Domain;

/// <summary>
/// <c>parliament.legal_act</c> (design 5.1, 7.2): an act the Seimas adopted, as the Register of Legal Acts (TAR) lists it in
/// data.gov.lt's dataset 2613. Keyed by TAR's document id; deleted when the source stops listing it. Not tied to a bill:
/// which bill an act was adopted from is worked out when it is read (<see cref="LegalActMatch"/>).
/// </summary>
internal sealed class LegalAct
{
    /// <summary>TAR's document id (<c>dokumento_id</c>, 32 hexadecimal characters), the last part of its e-tar.lt address.</summary>
    public string Id { get; set; } = "";

    /// <summary>The act's number (<c>atv_dok_nr</c>): <c>XV-1325</c>.</summary>
    public string Number { get; set; } = "";

    /// <summary>Its kind as TAR names it (<c>rusis</c>): "Įstatymas", "Nutarimas", "Konstitucinis įstatymas", "Statutas", "Rezoliucija".</summary>
    public string Kind { get; set; } = "";

    public string Title { get; set; } = "";

    /// <summary>The day the Seimas adopted it (<c>priimtas</c>).</summary>
    public DateOnly AdoptedOn { get; set; }

    /// <summary>The day it was published in TAR (<c>paskelbta_tar</c>).</summary>
    public DateOnly? PublishedOn { get; set; }

    /// <summary>
    /// When the site first read it with its publication day (design 8.13.3): the register lists an act some days after TAR
    /// published it. Null exactly while <see cref="PublishedOn"/> is.
    /// </summary>
    public DateTimeOffset? PublishedReadAt { get; set; }

    /// <summary>TAR's identification code (<c>tar_kodas</c>): <c>2026-19696</c>.</summary>
    public string? TarCode { get; set; }

    /// <summary>The day it comes into force (<c>isigalioja</c>).</summary>
    public DateOnly? InForceOn { get; set; }

    /// <summary>TAR's note on parts that come into force on another day (<c>isigal_sal</c>), as written there.</summary>
    public string? InForceNote { get; set; }

    /// <summary>The day it ceases to be in force (<c>negalioja</c>); null while it has none.</summary>
    public DateOnly? RepealedOn { get; set; }

    /// <summary>The act on e-tar.lt (<c>nuoroda</c>).</summary>
    public string Url { get; set; } = "";
}

/// <summary>Design 7.2: the limits of a stored act; a row past them is not kept, a note past its limit is cut.</summary>
internal static class LegalActRules
{
    public const int IdMaxLength = 64;

    public const int NumberMaxLength = 40;

    public const int KindMaxLength = 100;

    public const int TitleMaxLength = 2000;

    public const int TarCodeMaxLength = 40;

    public const int NoteMaxLength = 2000;

    public const int UrlMaxLength = 500;

    /// <summary>The Seimas as TAR names it (<c>priemusi_inst</c>): only its acts are asked for.</summary>
    public const string Seimas = "Lietuvos Respublikos Seimas";
}

/// <summary>
/// Design 7.2 (owner, 2026-12-16): which act the Seimas adopted from a bill. TAR's rows carry no bill number, so a bill is
/// matched to an act by the day of its adoption-stage result, which is the act's adoption day, and the title: the bill's
/// "… įstatymo projektas" is the act's "… įstatymas". Of that day's acts and bills, an act is a bill's when their
/// <see cref="Key">titles</see> are the same and no other act or bill of the day has that title; failing that, when both
/// amend the same act (<see cref="Amends"/>: "… įstatymo Nr. I-1489", "… kodekso") and no other act or bill of the day does,
/// since articles are often added or dropped from a title on the way. Anything less sure is no match: two bills of one day
/// with the same title get no act. Pure; <see cref="IParliamentQueries.BillAsync"/> applies it.
/// </summary>
internal static partial class LegalActMatch
{
    private static readonly CultureInfo Lithuanian = CultureInfo.GetCultureInfo("lt-LT");

    // A draft resolution or a law "Dėl …" is titled by its kind and the quoted title: Seimo nutarimo „Dėl …“ projektas.
    [GeneratedRegex(@"^(?:lietuvos respublikos\s+)?(?:seimo\s+nutarimo|seimo\s+rezoliucijos|seimo\s+statuto|konstitucinio\s+įstatymo|įstatymo)\s*[„""](?<title>.*)[“""”]\s*projektas\b.*$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex QuotedDraft();

    // An act "Dėl …" is titled "Lietuvos Respublikos įstatymas dėl …" in TAR.
    [GeneratedRegex(@"^(?:lietuvos respublikos\s+)?(?:įstatymas|nutarimas|statutas|rezoliucija)\s+(?=dėl\b)", RegexOptions.CultureInvariant)]
    private static partial Regex KindBeforeDel();

    [GeneratedRegex(@"lietuvos respublikos\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Republic();

    [GeneratedRegex(@"\(\s*(?:su\s+)?nauja redakcija\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex NewWording();

    [GeneratedRegex(@"\bnr\.\s*(?:nr\.\s*)?", RegexOptions.CultureInvariant)]
    private static partial Regex NumberMark();

    // "Nr. I- 671" is "Nr. I-671".
    [GeneratedRegex(@"\b(?<series>[ivxlc]+)-\s+(?<n>\d)", RegexOptions.CultureInvariant)]
    private static partial Regex SplitNumber();

    [GeneratedRegex(@"\s*-\s*", RegexOptions.CultureInvariant)]
    private static partial Regex Dash();

    [GeneratedRegex(@"\s+projektas\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Draft();

    [GeneratedRegex(@"^dėl\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Del();

    [GeneratedRegex(@"[^\w\-]+", RegexOptions.CultureInvariant)]
    private static partial Regex NotWord();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    // The act a title amends: its name up to its number ("švietimo įstatymo nr i - 1489"), or a code's or the Constitution's name.
    [GeneratedRegex(@"^(?<act>.*?\b(?:nr [ivxlc]+ - \d+|kodekso|konstitucijos))\b", RegexOptions.CultureInvariant)]
    private static partial Regex AmendedAct();

    /// <summary>
    /// A title as compared: lower case (Lithuanian), a draft's kind and quotation marks and "projektas" dropped, the last word
    /// in the nominative ("įstatymo" is "įstatymas"), "Lietuvos Respublikos", "(nauja redakcija)" and a leading "Dėl" left out,
    /// numbers and dashes written one way, punctuation and white space made single spaces.
    /// </summary>
    public static string Key(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var t = Spaces().Replace(title.Replace(' ', ' ').Replace(' ', ' ').Replace('–', '-').Replace('—', '-'), " ").Trim();
        t = t.ToLower(Lithuanian);
        if (QuotedDraft().Match(t) is { Success: true } quoted)
        {
            t = quoted.Groups["title"].Value;
        }

        t = t.Replace('„', ' ').Replace('“', ' ').Replace('”', ' ').Replace('"', ' ');
        t = NewWording().Replace(t, " ");
        t = Spaces().Replace(t, " ").Trim();
        t = KindBeforeDel().Replace(t, "");
        t = Republic().Replace(t, "");
        t = NumberMark().Replace(t, "nr. ");
        t = SplitNumber().Replace(t, "${series}-${n}");
        t = Dash().Replace(t, " - ");
        t = Draft().Replace(t.Trim(), "");
        t = Nominative(t);
        t = Del().Replace(t, "");
        t = NotWord().Replace(t, " ");
        return Spaces().Replace(t, " ").Trim();
    }

    /// <summary>The act a title amends (<see cref="AmendedAct"/>), as <see cref="Key"/> writes it; null for a title that names none.</summary>
    public static string? Amends(string title) =>
        AmendedAct().Match(Key(title)) is { Success: true } m ? m.Groups["act"].Value : null;

    /// <summary>
    /// The act adopted from <paramref name="bill"/>: of <paramref name="acts"/> (id, title), the acts adopted on a day the
    /// bill had an adoption-stage result, and <paramref name="bills"/> (number, title), every bill with such a result that
    /// day, the bill included; its id, or null when none is sure.
    /// </summary>
    public static string? Match(
        string bill, IReadOnlyCollection<(string Number, string Title)> bills, IReadOnlyCollection<(string Id, string Title)> acts)
    {
        ArgumentNullException.ThrowIfNull(bills);
        ArgumentNullException.ThrowIfNull(acts);
        var own = bills.FirstOrDefault(b => b.Number == bill);
        if (own.Number is null)
        {
            return null;
        }

        var others = bills.Where(b => b.Number != bill).ToList();
        var key = Key(own.Title);
        var same = acts.Where(a => Key(a.Title) == key).ToList();
        if (same.Count == 1 && others.All(b => Key(b.Title) != key))
        {
            return same[0].Id;
        }

        if (same.Count > 1 || Amends(own.Title) is not { } amended)
        {
            return null;
        }

        var amending = acts.Where(a => Amends(a.Title) == amended).ToList();
        return amending.Count == 1 && others.All(b => Amends(b.Title) != amended) ? amending[0].Id : null;
    }

    /// <summary>The title's last word in the nominative: "… įstatymo" is "… įstatymas", "konstitucinio įstatymo" is "konstitucinis įstatymas".</summary>
    private static string Nominative(string t)
    {
        foreach (var (genitive, nominative) in Endings)
        {
            if (t.EndsWith(genitive, StringComparison.Ordinal))
            {
                return t[..^genitive.Length] + nominative;
            }
        }

        return t;
    }

    private static readonly (string Genitive, string Nominative)[] Endings =
    [
        ("konstitucinio įstatymo", "konstitucinis įstatymas"),
        ("laikinojo įstatymo", "laikinasis įstatymas"),
        ("įstatymo", "įstatymas"),
        ("nutarimo", "nutarimas"),
        ("statuto", "statutas"),
        ("rezoliucijos", "rezoliucija"),
    ];
}
