using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;
using Microsoft.Extensions.Localization;

namespace Lt2.Web.Client.Appeals;

/// <summary>The groups of the list to mention from, in the order they stand.</summary>
public enum MentionGroup
{
    Initiators,
    Mps,
    OnBill,
    Members,
    Considered,
    Decided,
}

/// <summary>
/// What a text may mention, as the list to choose from shows it, with the words it is found by: an MP or a member with a public
/// profile (design 8.36), or a proposal to the bill (design 8.33.7). <paramref name="Key"/> names it in the elements' ids.
/// </summary>
public sealed record MentionChoice(string Key, MentionGroup Group, string Title, string Fine, string Words)
{
    public MentionedMpResponse? Mp { get; init; }

    public MentionedMemberResponse? Member { get; init; }

    public NamedProposalResponse? Proposal { get; init; }

    /// <summary>What is written into the text in place of "@" and the words after it.</summary>
    public string Written => Proposal is null ? Title : $"„{Title}“";
}

/// <summary>Which MPs, members and proposals the written words mean: in the search field, or after "@" in the text itself.</summary>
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
            return new MentionChoice(m.Slug, m.Initiator ? MentionGroup.Initiators : MentionGroup.Mps, name, m.Faction ?? "", PlainLetters.Of(name)) { Mp = new MentionedMpResponse(m.Slug, name) };
        }).ToList();
    }

    /// <summary>The members as the server orders them: those who wrote on the bill (<see cref="MentionGroup.OnBill"/>), or those found by name.</summary>
    public static IReadOnlyList<MentionChoice> Of(BillPeopleResponse people, MentionGroup group)
    {
        ArgumentNullException.ThrowIfNull(people);
        return people.Items.Select(p =>
            new MentionChoice(p.ProfileId, group, p.Name, p.About ?? "", PlainLetters.Of(p.Name)) { Member = new MentionedMemberResponse(p.ProfileId, p.Name) }).ToList();
    }

    /// <summary>The described proposals, those still considered first, each group in the order the page has them.</summary>
    public static IReadOnlyList<MentionChoice> Of(IStringLocalizer<AppealUi> l, BillProposalsResponse proposals)
    {
        ArgumentNullException.ThrowIfNull(proposals);
        return From(l, proposals.Items, MentionGroup.Considered).Concat(From(l, proposals.Decided, MentionGroup.Decided)).ToList();
    }

    /// <summary>
    /// Those that hold every word, in a person's name or a proposal's title, description or maker's name: "seim jonait" finds a proposal
    /// about the Seimas by Jonaitienė. No words: all of them.
    /// </summary>
    public static IReadOnlyList<MentionChoice> Matching(IEnumerable<MentionChoice> choices, string words)
    {
        var wanted = PlainLetters.Of(words).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return choices.Where(c => wanted.All(w => c.Words.Contains(w, StringComparison.Ordinal))).ToList();
    }

    /// <summary>
    /// The first <see cref="Shown"/>, the MPs, then the members, then the proposals. No kind hides another: the places go round the
    /// kinds one by one, and what one cannot fill goes to the others.
    /// </summary>
    public static IReadOnlyList<MentionChoice> First(IReadOnlyList<MentionChoice> found)
    {
        ArgumentNullException.ThrowIfNull(found);
        List<MentionChoice>[] kinds = [[.. found.Where(c => c.Mp is not null)], [.. found.Where(c => c.Member is not null)], [.. found.Where(c => c.Proposal is not null)]];
        var places = new int[kinds.Length];
        for (var left = Math.Min(Shown, found.Count); left > 0;)
        {
            for (var k = 0; k < kinds.Length && left > 0; k++)
            {
                if (places[k] < kinds[k].Count)
                {
                    places[k]++;
                    left--;
                }
            }
        }

        return kinds.SelectMany((kind, k) => kind.Take(places[k])).ToList();
    }

    private static IEnumerable<MentionChoice> From(IStringLocalizer<AppealUi> l, IEnumerable<BillProposalResponse> proposals, MentionGroup group) =>
        proposals.Where(p => p.Title is not null).Select(p =>
        {
            var names = p.Authors.Select(a => a.Name).ToList();
            return new MentionChoice(
                p.Id.ToString(), group, p.Title!, $"{ProposalWords.Makers(l, names, p.Institution)} · {Display.Day(p.RegisteredOn)}",
                PlainLetters.Of($"{p.Title} {p.Text} {string.Join(' ', names)} {p.Institution}"))
            {
                Proposal = new NamedProposalResponse(p.Id, p.Title!, names, p.Institution),
            };
        });
}
