using Lt2.Api.Contracts.Parliament;
using Lt2.Api.Contracts.Appeals;

namespace Lt2.Web.Client.Appeals;

/// <summary>A proposal that a text may mention (design 8.33.7), as the list to choose from shows it, with the words it is found by.</summary>
public sealed record ProposalChoice(NamedProposalResponse Named, DateOnly RegisteredOn, bool Open, string Words);

/// <summary>Which of a bill's proposals the written words mean: in the search field, or after "@" in the text itself.</summary>
public static class ProposalChoices
{
    /// <summary>How many the list shows at once; more words narrow it.</summary>
    public const int Shown = 20;

    /// <summary>The described ones, those still considered first, each group in the order the page has them.</summary>
    public static IReadOnlyList<ProposalChoice> Of(BillProposalsResponse proposals)
    {
        ArgumentNullException.ThrowIfNull(proposals);
        return From(proposals.Items, open: true).Concat(From(proposals.Decided, open: false)).ToList();
    }

    /// <summary>
    /// Those that hold every word, in the title, the description or a maker's name: "seim jonait" finds one about the Seimas by
    /// Jonaitienė. No words: all of them.
    /// </summary>
    public static IReadOnlyList<ProposalChoice> Matching(IEnumerable<ProposalChoice> choices, string words)
    {
        var wanted = Fold(words).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return choices.Where(c => wanted.All(w => c.Words.Contains(w, StringComparison.Ordinal))).ToList();
    }

    private static IEnumerable<ProposalChoice> From(IEnumerable<BillProposalResponse> proposals, bool open) =>
        proposals.Where(p => p.Title is not null).Select(p =>
        {
            var names = p.Authors.Select(a => a.Name).ToList();
            return new ProposalChoice(
                new NamedProposalResponse(p.Id, p.Title!, names, p.Institution), p.RegisteredOn, open,
                Fold($"{p.Title} {p.Text} {string.Join(' ', names)} {p.Institution}"));
        });

    /// <summary>Small letters without their Lithuanian marks, so "seimos" finds "Šeimos" (the browser has no tables to do it with).</summary>
    private static string Fold(string text) => string.Concat(text.ToLowerInvariant().Select(c => c switch
    {
        'ą' => 'a',
        'č' => 'c',
        'ę' or 'ė' => 'e',
        'į' => 'i',
        'š' => 's',
        'ų' or 'ū' => 'u',
        'ž' => 'z',
        _ => c,
    }));
}
