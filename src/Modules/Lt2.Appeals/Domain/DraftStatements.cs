using System.Text.RegularExpressions;
using Lt2.SharedKernel;

namespace Lt2.Appeals.Domain;

/// <summary>
/// The public note of an AI answer as it may be shown (design 8.13): it says what was read and what was left out, never that a
/// document was missing. The assistant is not told what it was not sent, so such a claim can be false: the server may have read
/// that very document, or never looked for it. The prompts forbid the claim; this holds when an answer makes it all the same.
/// </summary>
internal static partial class DraftStatements
{
    /// <summary>
    /// <paramref name="statement"/> without the sentences and list items that say a document was not there, or that speak of a
    /// comparison version the assistant was not sent. What such a sentence says was left out is kept, and when no other sentence
    /// says what was read, the documents of <paramref name="sent"/> are named in its place.
    /// </summary>
    public static string Publishable(string statement, IReadOnlyList<BillDocument> sent)
    {
        // A pasted text may be a comparison version itself; of the documents the server reads it is always its own kind.
        var comparisonUnknown = sent.All(d => d.Kind is not (BillDocumentKinds.Comparison or BillDocumentKinds.Pasted));
        var changed = false;
        var lines = new List<string>();
        foreach (var line in statement.Split('\n'))
        {
            var sentences = SentenceEnd().Split(line);
            var kept = sentences.Select(s => Kept(s, comparisonUnknown)).ToList();
            if (kept.SequenceEqual(sentences, StringComparer.Ordinal))
            {
                lines.Add(line);
                continue;
            }

            changed = true;
            if (string.Join(' ', kept.Where(s => s.Length > 0)) is { Length: > 0 } rest)
            {
                lines.Add(rest);
            }
        }

        if (!changed)
        {
            return statement;
        }

        // "Praleista:" whose list is gone says nothing.
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].TrimEnd().EndsWith(':') && (i == lines.Count - 1 || !lines[i + 1].TrimStart().StartsWith("- ", StringComparison.Ordinal)))
            {
                lines[i] = ListHeading().Replace(lines[i], "").TrimEnd();
                if (lines[i].Length == 0)
                {
                    lines.RemoveAt(i);
                }
            }
        }

        var text = AppealRules.NormaliseText(string.Join('\n', lines));
        if (SaysWhatWasRead().IsMatch(text))
        {
            return text;
        }

        var read = "Perskaityta: " + string.Join(", ", sent.Select(d => Name(d.Kind)).Distinct(StringComparer.Ordinal)) + ".";
        var whole = text.Length == 0 ? read : read + (text.StartsWith("- ", StringComparison.Ordinal) ? "\n" : " ") + text;
        return whole.Length <= StatementRules.MaxLength ? whole : text;
    }

    /// <summary>The sentence itself, what it says was left out when it makes the claim too, or nothing.</summary>
    private static string Kept(string sentence, bool comparisonUnknown)
    {
        // A claim in brackets goes with its brackets.
        var plain = Brackets().Replace(sentence, m => Claim(m.Value, comparisonUnknown) is null ? m.Value : "");
        if (Claim(plain, comparisonUnknown) is not { } claim)
        {
            return plain;
        }

        // An item of the list of what was left out is such a sentence without the word.
        var item = plain.StartsWith("- ", StringComparison.Ordinal);
        var leftOut = item ? 0 : LeftOut().Match(plain) is { Success: true } word ? word.Index : -1;
        if (leftOut < 0)
        {
            return "";
        }

        if (leftOut > claim)
        {
            var rest = plain[leftOut..];
            return Claim(rest, comparisonUnknown) is null ? char.ToUpperInvariant(rest[0]) + rest[1..] : "";
        }

        var end = plain.LastIndexOfAny([',', ';'], claim);
        return end > leftOut ? plain[..end].TrimEnd() + (item ? "" : ".") : "";
    }

    /// <summary>Where the claim starts; null without one.</summary>
    private static int? Claim(string text, bool comparisonUnknown)
    {
        var claim = NotThere().Match(text);
        var named = comparisonUnknown ? ComparisonNamed().Match(text) : Match.Empty;
        return (claim.Success, named.Success) switch
        {
            (true, true) => Math.Min(claim.Index, named.Index),
            (true, false) => claim.Index,
            (false, true) => named.Index,
            _ => null,
        };
    }

    private static string Name(string kind) => kind switch
    {
        BillDocumentKinds.ExplanatoryNote => "aiškinamasis raštas",
        BillDocumentKinds.EarlierExplanatoryNote => "ankstesnės projekto redakcijos aiškinamasis raštas",
        BillDocumentKinds.BillText => "projekto tekstas",
        BillDocumentKinds.Comparison => "lyginamasis variantas",
        _ => "moderatoriaus pateiktas tekstas",
    };

    private const string Comparison = @"lyginam\w*\s+variant\w*";

    // Not "variante", "rašte", "tekste": what a document does not say is no claim that there was none.
    private const string Document = @"(?:lyginam\w*\s+variant(?!e\b)\w*|aiškinam\w*\s+rašt(?!e\b)\w*|projekto\s+tekst(?!e\b)\w*)";

    private const string Absent = @"(?:nebuvo|nėra|nebūta|neturė\w*|neturi\w*|nepateik\w*|nepridė\w*|negau\w*|nerast\w*|nerado\w*|neegzist\w*|neprieinam\w*|trūko|trūkst\w*|reikia|reikėt\w*)";

    [GeneratedRegex(@"(?<=[.!?])\s+(?=\p{Lu})", RegexOptions.CultureInvariant)]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\s*\([^()]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex Brackets();

    [GeneratedRegex(@"\bpraleis\w*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LeftOut();

    [GeneratedRegex(@"\bperskait\w*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SaysWhatWasRead();

    [GeneratedRegex(@"[^.!?]*:\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ListHeading();

    [GeneratedRegex(Comparison, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComparisonNamed();

    // The document's name and the absence with at most two words between them: "Lyginamojo varianto prie projekto nebuvo",
    // "Negavau lyginamojo varianto", "be lyginamojo varianto".
    [GeneratedRegex(Document + @"\s*:?(?:\s+\w+){0,2}\s+" + Absent + @"\b|\b(?:be|" + Absent + @")(?:\s+\w+){0,2}\s+" + Document, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotThere();
}
