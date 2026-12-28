using System.Globalization;
using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Infrastructure;

namespace Lt2.Parliament.Import.Agenda;

/// <summary>How the Seimas's agendas write a sitting's date and a bill's stage (design 8.4).</summary>
internal static partial class AgendaParser
{
    private static readonly string[] Months =
        ["sausio", "vasario", "kovo", "balandžio", "gegužės", "birželio", "liepos", "rugpjūčio", "rugsėjo", "spalio", "lapkričio", "gruodžio"];

    /// <summary>A sitting's date as written: "2026 m. lapkričio 17 d.".</summary>
    [GeneratedRegex(@"(?<y>\d{4})\s*m\.\s*(?<m>\p{L}+)\s+(?<d>\d{1,2})\s*d\.", RegexOptions.CultureInvariant)]
    private static partial Regex SittingDatePattern();

    /// <summary>
    /// The stage is named in the row: pateikimas, svarstymas or priėmimas, in any grammatical form; several in one
    /// cell, separated by commas ("Pateikimas, svarstymas, priėmimas"), are one combined stage.
    /// </summary>
    [GeneratedRegex(@"(?i)\b(?:pateikim|svarstym|priėmim)\w*(?:\s*,\s*(?:pateikim|svarstym|priėmim)\w*)*", RegexOptions.CultureInvariant)]
    private static partial Regex StagePattern();

    [GeneratedRegex(@"(?i)\b(?:pateikim|svarstym|priėmim)\w*", RegexOptions.CultureInvariant)]
    private static partial Regex StageWord();

    /// <summary>The first date written so in the text; null when there is none or it cannot be one.</summary>
    internal static DateOnly? DateOf(string text)
    {
        var match = SittingDatePattern().Match(text);
        if (!match.Success)
        {
            return null;
        }

        var month = Array.IndexOf(Months, match.Groups["m"].Value.ToLower(CultureInfo.GetCultureInfo("lt-LT"))) + 1;
        if (month == 0 || !int.TryParse(match.Groups["y"].Value, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(match.Groups["d"].Value, CultureInfo.InvariantCulture, out var day) || day > DateTime.DaysInMonth(year, month))
        {
            return null;
        }

        return new DateOnly(year, month, day);
    }

    /// <summary>
    /// The stage found first in the row, each word read by the same rule as the open data's stages (<see cref="VoteRules.Stage"/>);
    /// a combined stage ("Pateikimas, svarstymas, priėmimas") is its furthest one, since the day may end in it (design 8.11.1,
    /// owner 2026-11-18: the order within a day ranks a bill by how far it may go that day).
    /// </summary>
    internal static string? StageOf(string text) => StagePattern().Match(text) is { Success: true } m
        ? Codes.Of(StageWord().Matches(m.Value).Select(w => VoteRules.Stage(w.Value)).Max())
        : null;

    /// <summary>The month named in the genitive ("gruodžio" is 12), in any case; null for another word.</summary>
    public static int? Month(string genitive) => Array.IndexOf(Months, genitive.ToLower(CultureInfo.GetCultureInfo("lt-LT"))) is >= 0 and var i ? i + 1 : null;
}
