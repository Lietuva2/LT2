using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;
using Microsoft.Extensions.Localization;

namespace Lt2.Web.Client.Appeals;

/// <summary>The groups of the list to mention from, in the order they stand.</summary>
public enum MentionGroup
{
    Initiators,
    Mps,
    Considered,
    Decided,
}

/// <summary>
/// What a text may mention, as the list to choose from shows it, with the words it is found by: an MP (design 8.36) or a proposal
/// to the bill (design 8.33.7). <paramref name="Key"/> names it in the elements' ids.
/// </summary>
public sealed record MentionChoice(string Key, MentionGroup Group, string Title, string Fine, string Words)
{
    public MentionedMpResponse? Mp { get; init; }

    public NamedProposalResponse? Proposal { get; init; }

    /// <summary>What is written into the text in place of "@" and the words after it.</summary>
    public string Written => Mp is null ? $"„{Title}“" : Title;
}

/// <summary>Which MPs and proposals the written words mean: in the search field, or after "@" in the text itself.</summary>
public static class MentionChoices
{
    /// <summary>How many the list shows at once; more words narrow it.</summary>
    public const int Shown = 20;

    /// <summary>The MPs as the server orders them: the bill's initiators first, then the others by last name.</summary>
    public static IReadOnlyList<MentionChoice> Of(BillMpsResponse mps)
    {
        ArgumentNullException.ThrowIfNull(mps);
        return mps.Items.Select(m =>
        {
            var name = $"{m.FirstName} {m.LastName}";
            return new MentionChoice(m.Slug, m.Initiator ? MentionGroup.Initiators : MentionGroup.Mps, name, m.Faction ?? "", Fold(name)) { Mp = new MentionedMpResponse(m.Slug, name) };
        }).ToList();
    }

    /// <summary>The described proposals, those still considered first, each group in the order the page has them.</summary>
    public static IReadOnlyList<MentionChoice> Of(IStringLocalizer<AppealUi> l, BillProposalsResponse proposals)
    {
        ArgumentNullException.ThrowIfNull(proposals);
        return From(l, proposals.Items, MentionGroup.Considered).Concat(From(l, proposals.Decided, MentionGroup.Decided)).ToList();
    }

    /// <summary>
    /// Those that hold every word, in an MP's name or a proposal's title, description or maker's name: "seim jonait" finds a proposal
    /// about the Seimas by Jonaitienė. No words: all of them.
    /// </summary>
    public static IReadOnlyList<MentionChoice> Matching(IEnumerable<MentionChoice> choices, string words)
    {
        var wanted = Fold(words).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return choices.Where(c => wanted.All(w => c.Words.Contains(w, StringComparison.Ordinal))).ToList();
    }

    /// <summary>
    /// The first <see cref="Shown"/>, the MPs before the proposals. Neither kind hides the other: each has half of the places when both
    /// would fill them, and takes what the other leaves.
    /// </summary>
    public static IReadOnlyList<MentionChoice> First(IReadOnlyList<MentionChoice> found)
    {
        ArgumentNullException.ThrowIfNull(found);
        var proposals = found.Count(c => c.Proposal is not null);
        var mps = found.Where(c => c.Mp is not null).Take(Math.Max(Shown / 2, Shown - proposals)).ToList();
        return [.. mps, .. found.Where(c => c.Proposal is not null).Take(Shown - mps.Count)];
    }

    private static IEnumerable<MentionChoice> From(IStringLocalizer<AppealUi> l, IEnumerable<BillProposalResponse> proposals, MentionGroup group) =>
        proposals.Where(p => p.Title is not null).Select(p =>
        {
            var names = p.Authors.Select(a => a.Name).ToList();
            return new MentionChoice(
                p.Id.ToString(), group, p.Title!, $"{ProposalWords.Makers(l, names, p.Institution)} · {Display.Day(p.RegisteredOn)}",
                Fold($"{p.Title} {p.Text} {string.Join(' ', names)} {p.Institution}"))
            {
                Proposal = new NamedProposalResponse(p.Id, p.Title!, names, p.Institution),
            };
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
