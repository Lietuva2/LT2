using System.Net;
using System.Text.RegularExpressions;

namespace Lt2.Parliament.Import.Agenda;

/// <summary>e-seimas's document search form as its page left it: where it posts, and every field a browser would send.</summary>
internal sealed record AgendaSearchForm(string Action, IReadOnlyList<KeyValuePair<string, string>> Fields, string Button);

/// <summary>A sitting day's draft agenda the search found: its TAK document id and the day its title names.</summary>
internal sealed record AgendaSearchHit(string Id, DateOnly Day);

/// <summary>
/// Design 8.4, "Reading the draft agenda": finding the sitting days' draft agendas through e-seimas's document search, a
/// JSF (PrimeFaces) form a plain GET does not run. The page's form is read as a browser leaves it (hidden and text inputs,
/// checked boxes and radios, each select's selected option or its first); the kind "Darbotvarkė" and the title words
/// "posėdžių darbotvarkė" are filled in by the end of the field's name, since the names carry generated ids; and the search
/// button is pressed as PrimeFaces presses it, by a partial request. The answer's results table lists documents newest
/// first; only the titles "… Seimo 2026 m. gruodžio 22 d. (antradienio) posėdžių darbotvarkė" are sitting days' agendas
/// (the same words find the elders' and municipal agendas too).
/// </summary>
internal static partial class AgendaSearch
{
    public const string FormId = "searchCompositeComponent:contentForm";

    /// <summary>The kind "Darbotvarkė" in the search's kind list.</summary>
    public const string AgendaKind = "clsDHSSort.181";

    public const string TitleWords = "posėdžių darbotvarkė";

    private const string KindSuffix = ":sortDropdown_input";
    private const string TitleSuffix = ":paramTitle";
    private const string ButtonSuffix = ":searchParamPane:searchButton";

    [GeneratedRegex(@"(?i)<form\b[^>]*\bid=""searchCompositeComponent:contentForm""[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex FormStart();

    [GeneratedRegex(@"(?i)</form\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex FormEnd();

    [GeneratedRegex(@"(?i)<(?<tag>input|select|textarea|button)\b[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex Control();

    [GeneratedRegex(@"(?i)</select\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex SelectEnd();

    [GeneratedRegex(@"(?i)</textarea\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex TextareaEnd();

    [GeneratedRegex(@"(?i)<option\b[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex Option();

    [GeneratedRegex(@"(?i)\s(?<name>[\w:.-]+)(?:\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s""'>/]+)))?", RegexOptions.CultureInvariant)]
    private static partial Regex Attribute();

    [GeneratedRegex(@"(?i)id=""searchCompositeComponent:contentForm:resultsTable_data""", RegexOptions.CultureInvariant)]
    private static partial Regex ResultsStart();

    [GeneratedRegex(@"(?i)</tbody\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex ResultsEnd();

    [GeneratedRegex(@"(?i)<tr\b[^>]*\bdata-rk=""(?<id>[0-9a-f]{32})""", RegexOptions.CultureInvariant)]
    private static partial Regex ResultRow();

    [GeneratedRegex(@"(?is)<a\b[^>]*\bhref=""[^""]*documentId=[0-9a-f]{32}[^""]*category=(?<category>[A-Z]+)[^""]*""[^>]*>(?<title>.*?)</a>", RegexOptions.CultureInvariant)]
    private static partial Regex TitleLink();

    [GeneratedRegex(@"(?i)\bSeimo\s+(?<date>\d{4}\s*m\.\s*\p{L}+\s+\d{1,2}\s*d\.)\s*\(\p{L}+\)\s*posėdžių\s+darbotvarkė\b", RegexOptions.CultureInvariant)]
    private static partial Regex SittingAgendaTitle();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();

    /// <summary>The search form in the search page, or null when the page has none or the fields to fill are missing.</summary>
    public static AgendaSearchForm? Form(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var start = FormStart().Match(page);
        if (!start.Success)
        {
            return null;
        }

        var action = Attributes(start.Value).GetValueOrDefault("action");
        var end = FormEnd().Match(page, start.Index + start.Length);
        var form = page[(start.Index + start.Length)..(end.Success ? end.Index : page.Length)];
        var fields = new List<KeyValuePair<string, string>>();
        string? button = null;
        for (var control = Control().Match(form); control.Success; control = control.NextMatch())
        {
            var attributes = Attributes(control.Value);
            if (attributes.GetValueOrDefault("name") is not { Length: > 0 } name || attributes.ContainsKey("disabled"))
            {
                continue;
            }

            switch (control.Groups["tag"].Value.ToLowerInvariant())
            {
                case "button":
                    button ??= name.EndsWith(ButtonSuffix, StringComparison.Ordinal) ? name : null;
                    break;
                case "select":
                    var close = SelectEnd().Match(form, control.Index + control.Length);
                    var options = form[(control.Index + control.Length)..(close.Success ? close.Index : form.Length)];
                    var chosen = Option().Matches(options).Select(o => Attributes(o.Value)).ToList();
                    var selected = chosen.FirstOrDefault(o => o.ContainsKey("selected")) ?? chosen.FirstOrDefault();
                    if (selected is not null)
                    {
                        fields.Add(new(name, selected.GetValueOrDefault("value") ?? ""));
                    }

                    break;
                case "textarea":
                    var after = TextareaEnd().Match(form, control.Index + control.Length);
                    fields.Add(new(name, WebUtility.HtmlDecode(form[(control.Index + control.Length)..(after.Success ? after.Index : form.Length)])));
                    break;
                default:
                    var type = (attributes.GetValueOrDefault("type") ?? "text").ToLowerInvariant();
                    if (type is "submit" or "button" or "image" or "file" or "reset")
                    {
                        break;
                    }

                    if (type is "checkbox" or "radio")
                    {
                        if (attributes.ContainsKey("checked"))
                        {
                            fields.Add(new(name, attributes.GetValueOrDefault("value") ?? "on"));
                        }

                        break;
                    }

                    fields.Add(new(name, attributes.GetValueOrDefault("value") ?? ""));
                    break;
            }
        }

        var complete = action is { Length: > 0 } && button is not null
            && fields.Any(f => f.Key.EndsWith(KindSuffix, StringComparison.Ordinal))
            && fields.Any(f => f.Key.EndsWith(TitleSuffix, StringComparison.Ordinal))
            && fields.Any(f => f.Key == "jakarta.faces.ViewState");
        return complete ? new AgendaSearchForm(action!, fields, button!) : null;
    }

    /// <summary>The fields of the partial request that presses the search button with the kind and title words filled in.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Request(AgendaSearchForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var fields = form.Fields
            .Select(f => f.Key.EndsWith(KindSuffix, StringComparison.Ordinal) ? new KeyValuePair<string, string>(f.Key, AgendaKind)
                : f.Key.EndsWith(TitleSuffix, StringComparison.Ordinal) ? new KeyValuePair<string, string>(f.Key, TitleWords)
                : f)
            .ToList();
        fields.Add(new("jakarta.faces.partial.ajax", "true"));
        fields.Add(new("jakarta.faces.source", form.Button));
        fields.Add(new("jakarta.faces.partial.execute", "@all"));
        fields.Add(new("jakarta.faces.partial.render", FormId));
        fields.Add(new(form.Button, form.Button));
        return fields;
    }

    /// <summary>
    /// The sitting days' draft agendas in the search's answer, newest first, a day once (its newest document), or null when
    /// the answer has no results table (the session was not kept, or the layout changed).
    /// </summary>
    public static IReadOnlyList<AgendaSearchHit>? Hits(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var start = ResultsStart().Match(answer);
        if (!start.Success)
        {
            return null;
        }

        var end = ResultsEnd().Match(answer, start.Index);
        var table = answer[start.Index..(end.Success ? end.Index : answer.Length)];
        var rows = ResultRow().Matches(table);
        var hits = new List<AgendaSearchHit>();
        for (var r = 0; r < rows.Count; r++)
        {
            var row = table[rows[r].Index..(r + 1 < rows.Count ? rows[r + 1].Index : table.Length)];
            if (TitleLink().Match(row) is not { Success: true } link || link.Groups["category"].Value != "TAK")
            {
                continue;
            }

            var title = Space().Replace(WebUtility.HtmlDecode(Tag().Replace(link.Groups["title"].Value, " ")), " ").Trim();
            if (SittingAgendaTitle().Match(title) is { Success: true } heading
                && AgendaParser.DateOf(heading.Groups["date"].Value) is { } day
                && hits.All(h => h.Day != day))
            {
                hits.Add(new AgendaSearchHit(rows[r].Groups["id"].Value, day));
            }
        }

        return hits;
    }

    private static Dictionary<string, string?> Attributes(string tag)
    {
        var attributes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var inner = tag.TrimStart('<');
        var space = inner.IndexOfAny([' ', '\t', '\n', '\r']);
        if (space < 0)
        {
            return attributes;
        }

        foreach (Match a in Attribute().Matches(inner[space..]))
        {
            attributes.TryAdd(a.Groups["name"].Value, a.Groups["value"].Success ? WebUtility.HtmlDecode(a.Groups["value"].Value) : null);
        }

        return attributes;
    }
}
