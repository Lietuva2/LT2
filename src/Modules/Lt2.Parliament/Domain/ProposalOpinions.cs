using Lt2.Parliament.Import.Debates;
using Lt2.SharedKernel;
using Lt2.Vocabulary;

namespace Lt2.Parliament.Domain;

/// <summary>
/// <c>parliament.conclusion_opinion</c> (design 8.33.2): one line of a main committee's conclusion on a proposal the MPs made, in
/// the document's order: whose it names, its day, the part of the bill and what the committee thought of it.
/// </summary>
internal sealed class ConclusionOpinion
{
    public string DocumentId { get; set; } = "";

    /// <summary>Its place among the document's lines on MPs' proposals, 1 first.</summary>
    public int Position { get; set; }

    /// <summary>The MPs as the document writes them, without the day: "Seimo nariai J.Petraitis, O.Jonaitienė ir kt.".</summary>
    public string Makers { get; set; } = "";

    /// <summary>The day the proposal is dated, as the conclusion gives it.</summary>
    public DateOnly ProposedOn { get; set; }

    /// <summary>"3 straipsnis"; null when the line names none.</summary>
    public string? Part { get; set; }

    /// <summary>One of <see cref="ProposalOutcomes"/>; null for a wording the reader does not know.</summary>
    public string? Opinion { get; set; }
}

/// <summary>An MP as a conclusion names one: "J.Petraitis" or "Jonas Petraitis", in the nominative.</summary>
internal sealed record MakerName(string First, string Surname);

/// <summary>
/// Design 8.33.2 as pure functions (owner, 2026-12-23): which listed proposal each line of a main committee's conclusion is on. A
/// line names no document, only the MPs and the day, so an opinion is told only when it can be of no other proposal. It is the
/// committee's opinion and never a decision of the Seimas.
/// </summary>
internal static class ProposalOpinionRules
{
    /// <summary>
    /// What the committee thought of each of one bill's proposals it can be told of; the others are missing. Of several
    /// conclusions that speak of a proposal the latest counts.
    /// </summary>
    /// <param name="listed">Every listed, not withdrawn proposal of the bill.</param>
    /// <param name="conclusions">The bill's conclusions, the oldest first, each with its address and its lines.</param>
    public static IReadOnlyDictionary<Guid, ProposalOpinionFact> Opinions(
        IReadOnlyCollection<ProposalToSettle> listed, IEnumerable<(string Address, IReadOnlyList<ConclusionOpinion> Lines)> conclusions)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(conclusions);
        var opinions = new Dictionary<Guid, ProposalOpinionFact>();
        foreach (var (address, lines) in conclusions)
        {
            // The lines that may be on the same proposals are judged together: one proposal has a line for each article it changes.
            var groups = lines.Select(l => (Line: l, On: Candidates(listed, l))).Where(l => l.On.Count > 0)
                .GroupBy(l => string.Join('|', l.On.Select(p => p.Id).Order())).ToList();
            foreach (var group in groups)
            {
                var on = group.First().On;
                var said = group.Select(l => l.Line).ToList();
                var documents = on.GroupBy(p => StenogramParts.DocumentId(p.Url) ?? p.Url, StringComparer.OrdinalIgnoreCase).Count();
                var known = said.TrueForAll(l => l.Opinion is not null);

                // Another group's line may be on one of these too: which of them it is cannot be told.
                if (groups.Any(g => g.Key != group.Key && g.First().On.Any(on.Contains)))
                {
                    continue;
                }

                ProposalOpinionFact? fact = null;
                if (known && said.DistinctBy(l => l.Opinion).Count() == 1 && said.Count >= documents)
                {
                    fact = new ProposalOpinionFact([new ProposalOpinionPart(said[0].Opinion!, null)], address);
                }
                else if (known && documents == 1)
                {
                    // An article with lines of its own for each paragraph, some agreed with and some not, was agreed with in part.
                    fact = new ProposalOpinionFact(
                        said.GroupBy(l => l.Part ?? ProposalParts.Other).OrderBy(g => g.Key == ProposalParts.Other)
                            .Select(g => new ProposalOpinionPart(g.DistinctBy(l => l.Opinion).Count() == 1 ? g.First().Opinion! : ProposalOutcomes.Partly, g.Key)).ToList(),
                        address);
                }

                foreach (var p in on)
                {
                    if (fact is not null)
                    {
                        opinions[p.Id] = fact;
                    }
                    else
                    {
                        opinions.Remove(p.Id); // a later conclusion speaks of it, and what it says cannot be told
                    }
                }
            }
        }

        return opinions;
    }

    /// <summary>A conclusion gives the day a proposal is dated; it may be registered some days later (a Friday's on Monday).</summary>
    private const int DaysToRegister = 3;

    private static List<ProposalToSettle> Candidates(IReadOnlyCollection<ProposalToSettle> listed, ConclusionOpinion line)
    {
        var (names, andOthers) = Makers(line.Makers);
        if (names.Count == 0)
        {
            return [];
        }

        var possible = listed.Where(p => p.RegisteredOn >= line.ProposedOn && p.RegisteredOn <= line.ProposedOn.AddDays(DaysToRegister) && names.All(n => p.Authors.Any(a => IsNamed(n, a)))).ToList();
        var exact = possible.Where(p => andOthers ? p.Authors.Count > names.Count : p.Authors.Count == names.Count).ToList();
        return exact.Count > 0 ? exact : possible;
    }

    /// <summary>"Seimo nariai J.Petraitis, O.Jonaitienė ir kt." read: the MPs named, and whether there are others.</summary>
    public static (IReadOnlyList<MakerName> Names, bool AndOthers) Makers(string makers)
    {
        ArgumentNullException.ThrowIfNull(makers);
        var words = makers.Replace(".", ". ", StringComparison.Ordinal).Split([' ', '\u00a0'], StringSplitOptions.RemoveEmptyEntries);
        var names = new List<MakerName>();
        var others = false;
        var name = new List<string>();
        foreach (var word in words)
        {
            var bare = word.Trim(',', ';', ':', '(', ')');
            if (bare is "ir" or "bei")
            {
                End();
                continue;
            }

            if (bare is "kt." or "kiti")
            {
                others = true;
                continue;
            }

            if (bare.Length > 0 && char.IsUpper(bare[0]) && bare is not ("Seimo" or "LR" or "Lietuvos" or "Respublikos"))
            {
                name.Add(bare);
            }

            if (word[^1] is ',' or ';')
            {
                End();
            }
        }

        End();
        return (names, others);

        void End()
        {
            if (name.Count > 1)
            {
                names.Add(new MakerName(name[0], name[^1]));
            }

            name.Clear();
        }
    }

    /// <summary>Whether "J. Petraitis" or "Jonas Petraitis" is the MP: the first name or its initial, and the surname.</summary>
    public static bool IsNamed(MakerName named, string mp)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(mp);
        var words = mp.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1
            && string.Equals(words[^1], named.Surname, StringComparison.OrdinalIgnoreCase)
            && (named.First.EndsWith('.')
                ? char.ToUpperInvariant(words[0][0]) == char.ToUpperInvariant(named.First[0])
                : string.Equals(words[0], named.First, StringComparison.OrdinalIgnoreCase));
    }
}
