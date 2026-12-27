using System.Globalization;
using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Debates;
using Lt2.Parliament.Import.Parsing;
using Lt2.SharedKernel;
using Lt2.Vocabulary;

namespace Lt2.Parliament.Domain;

/// <summary>A listed proposal as the rule on what the Seimas decided sees it: its bill, day, document and the MPs who made it.</summary>
internal sealed record ProposalToSettle(Guid Id, Guid BillId, DateOnly RegisteredOn, string Url, IReadOnlyList<string> Authors);

/// <summary>A vote at Svarstymas or Priėmimas that is on amendments, with every bill it is on and its Vilnius day.</summary>
internal sealed record AmendmentVote(long Id, IReadOnlyCollection<Guid> BillIds, BillStage Stage, DateOnly On, DateTimeOffset HeldAt, string Wording);

/// <summary>An MP as a vote's wording names one: "J. Petraičio".</summary>
internal sealed record NamedAuthor(char Initial, string Surname);

/// <summary>
/// A vote's wording on one proposal, read: what it decided (<see cref="ProposalOutcomes"/>, null when it cannot be told), the part
/// it was on ("3 straipsnis", null for the whole), whose proposal, whether others made it too, and whether the wording says that
/// the same MPs made more than one ("antro pasiūlymo", "pasiūlymo (32)").
/// </summary>
/// <param name="Unclear">It names somebody, but not in a form that says it was on a proposal of theirs.</param>
internal sealed record ReadProposalVote(string? Outcome, string? Part, IReadOnlyList<NamedAuthor> Authors, bool AndOthers, bool OneOfSeveral, bool Unclear = false);

/// <summary>A proposal a vote was on, and the part the vote names ("3 straipsnis", null for the whole).</summary>
internal sealed record ProposalVotedOn(Guid ProposalId, string? Part);

/// <summary>
/// Design 8.33.2 as pure functions (owner, 2026-12-23): what the Seimas decided on each proposal, from the plenary votes the open
/// data holds. A vote names no document, only the MPs ("Nepritarta – dėl 3 straipsnio J. Petraičio ir O. Jonaitienės pataisos,
/// kuriai nepritarė pagrindinis komitetas"), so a proposal has a decision only when the vote can be on no other one; anything
/// doubtful gives none. The main committee's opinion alone is no decision, and not every decision ends the proposal (<see cref="ProposalVoteRules.Settles"/>).
/// </summary>
internal static partial class ProposalVoteRules
{
    private const string Name = @"\p{Lu}\.\s*(?:\p{Lu}\.\s*)?\p{Lu}[\p{L}’']+(?:-\p{Lu}\p{L}+)?";

    private const string Part = @"(?:preambulės|(?:naujo\s+)?\d+(?:[-–]\d+)?\s+straipsnio)";

    [GeneratedRegex(
        @"^dėl\s+(?<opinion>pagrindinio\s+komiteto\s+nuomonės\s+dėl\s+)?(?:(?<part>" + Part + @")\s+)?(?<whole>viso\s+)?" +
        @"(?<names>" + Name + @"(?:\s*,\s*" + Name + @")*(?:\s+ir\s+" + Name + @")?)(?<others>\s+ir\s+(?:kt\.|kit[ųo]s?\s+Seimo\s+nari[ųo]s?))?" +
        @"(?<whole>\s+visos\s+apimties)?(?<one>\s+(?:pirmo|pirmos|antro|antros|trečio|trečios|ketvirto|ketvirtos|penkto|penktos|šešto|šeštos|paskutinio|paskutinės))?" +
        @"\s+(?:pasiūlymo|pataisos)(?<one>\s+\(\d+\))?(?<whole>\s+\(visos\s+apimties\))?(?:\s+\(?dėl\s+(?<part>" + Part + @")\)?)?(?<consider>\s+svarstymo)?" +
        @"(?:\s*,\s*kuri(?:am|ai)\s+(?<opinionwas>nepritarė|iš\s+dalies\s+pritarė|pritarė)\s+(?:pagrindinis\s+komiteta\w*|Vyriausybė))?" +
        @"(?<theirs>\s+\(pagrindinio\s+komiteto\s+redakcijos\))?\s*\.?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex OnProposal();

    [GeneratedRegex(Name, RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    /// <summary>
    /// The wording read, or null when it is not on an MP's proposal, or only agreed to consider one ("Pritarta – dėl J. Petraičio
    /// pasiūlymo svarstymo"; a refusal to consider it is a rejection).
    /// </summary>
    public static ReadProposalVote? Read(string wording)
    {
        ArgumentNullException.ThrowIfNull(wording);
        var parts = wording.Split(" – ", 2, StringSplitOptions.TrimEntries);
        bool? passed = parts[0].ToUpperInvariant() switch
        {
            "PRITARTA" or "PRITARTA BENDRU SUTARIMU" => true,
            "NEPRITARTA" => false,
            _ => null,
        };
        var motion = parts.Length == 2 ? parts[1] : "";
        if (passed is null || motion.Length == 0)
        {
            return null;
        }

        if (OnProposal().Match(motion) is not { Success: true } read)
        {
            // It names somebody, but what it was on is not clear: nothing is then said of that MP's proposals.
            var named = Names(motion);
            return named.Count == 0 || motion.Contains("svarstyti", StringComparison.Ordinal) ? null : new ReadProposalVote(null, null, named, false, false, true);
        }

        if (read.Groups["consider"].Success && passed.Value)
        {
            return null;
        }

        var part = read.Groups["part"] is { Success: true } p ? Nominative(p.Value) : null;
        return new ReadProposalVote(
            Outcome(passed.Value, read), part, Names(read.Groups["names"].Value), read.Groups["others"].Success, read.Groups["one"].Success);
    }

    private static string? Outcome(bool passed, Match read)
    {
        var committee = Spaces().Replace(read.Groups["opinionwas"].Value, " ");
        var partly = committee == "iš dalies pritarė";
        if (read.Groups["opinion"].Success)
        {
            // The vote was on the committee's opinion of the proposal, not on the proposal.
            return !passed ? null : partly ? ProposalOutcomes.Partly : committee switch
            {
                "pritarė" => ProposalOutcomes.Accepted,
                "nepritarė" => ProposalOutcomes.Rejected,
                _ => null,
            };
        }

        if (read.Groups["theirs"].Success)
        {
            return passed ? ProposalOutcomes.Partly : null;
        }

        // Where the committee took over a part, a refusal of the whole leaves that part in, and an approval says which only for the whole.
        return partly ? passed && read.Groups["whole"].Success ? ProposalOutcomes.Accepted : null
            : passed ? ProposalOutcomes.Accepted
            : ProposalOutcomes.Rejected;
    }

    /// <summary>What the Seimas decided on each proposal it can be told of, the first vote first; the others are missing.</summary>
    /// <param name="listed">Every listed, not withdrawn proposal of every bill the votes are on.</param>
    /// <param name="consideredOn">The days the Seimas approved each bill after Svarstymas: a vote at Priėmimas is on a proposal registered since.</param>
    public static IReadOnlyDictionary<Guid, IReadOnlyList<ProposalDecisionFact>> Decisions(
        IReadOnlyCollection<ProposalToSettle> listed, IEnumerable<AmendmentVote> votes, IReadOnlyDictionary<Guid, DateOnly> consideredOn)
    {
        var decided = new Dictionary<Guid, IReadOnlyList<ProposalDecisionFact>>();
        foreach (var (id, on) in Matched(listed, votes, consideredOn))
        {
            // One doubtful vote, or two that say different things of the same, and nothing is said.
            var facts = on.Select(v => (v.Told, Fact: new ProposalDecisionFact(v.Read.Outcome ?? "", v.Read.Part, v.Vote.On, v.Vote.Id == 0 ? null : v.Vote.Id, v.Vote.Stage == BillStage.Adoption, v.Vote.HeldAt))).ToList();
            var whole = facts.Exists(f => f.Fact.Part is null);
            if (facts.TrueForAll(f => f.Told) && facts.GroupBy(f => f.Fact.Part).All(g => g.DistinctBy(f => f.Fact.Outcome).Count() == 1)
                && (!whole || facts.DistinctBy(f => f.Fact.Outcome).Count() == 1))
            {
                decided[id] = facts.Select(f => f.Fact).Where(f => !whole || f.Part is null).GroupBy(f => f.Part).Select(g => g.Last()).ToList();
            }
        }

        return decided;
    }

    /// <summary>
    /// Which proposal each vote was on (design 8.18), for the votes it can be told of; the others are missing. More than one entry
    /// is one document listed for several bills. It is told also when the outcome is not ("a refusal of the whole where the
    /// committee agreed with a part"), and not when a vote on that proposal hints that the same MPs made another, which is not listed.
    /// </summary>
    /// <param name="listed">As in <see cref="Decisions"/>.</param>
    /// <param name="consideredOn">As in <see cref="Decisions"/>.</param>
    public static IReadOnlyDictionary<long, IReadOnlyList<ProposalVotedOn>> VotedOn(
        IReadOnlyCollection<ProposalToSettle> listed, IEnumerable<AmendmentVote> votes, IReadOnlyDictionary<Guid, DateOnly> consideredOn)
    {
        var sure = Matched(listed, votes, consideredOn)
            .Where(f => !f.Value.Exists(v => v.Read.OneOfSeveral || v.Read.Unclear)
                        && f.Value.Where(v => v.Told).GroupBy(v => v.Read.Part).All(g => g.DistinctBy(v => v.Read.Outcome).Count() == 1));
        return sure.SelectMany(f => f.Value.Where(v => v.Vote.Id != 0).Select(v => (Vote: v.Vote.Id, On: new ProposalVotedOn(f.Key, v.Read.Part))))
            .GroupBy(v => v.Vote).ToDictionary(g => g.Key, IReadOnlyList<ProposalVotedOn> (g) => g.Select(v => v.On).ToList());
    }

    /// <summary>
    /// The votes on each proposal, the first first: <c>Told</c> when the vote says what became of it, a vote's id 0 when the
    /// proposal was among several and which vote was on which is not known.
    /// </summary>
    private static Dictionary<Guid, List<(AmendmentVote Vote, ReadProposalVote Read, bool Told)>> Matched(
        IReadOnlyCollection<ProposalToSettle> listed, IEnumerable<AmendmentVote> votes, IReadOnlyDictionary<Guid, DateOnly> consideredOn)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(votes);
        ArgumentNullException.ThrowIfNull(consideredOn);
        var byBill = listed.ToLookup(p => p.BillId);
        var found = new Dictionary<Guid, List<(AmendmentVote Vote, ReadProposalVote Read, bool Told)>>();
        var several = new Dictionary<string, (List<Guid> Ids, int Documents, List<(AmendmentVote Vote, ReadProposalVote Read)> Votes)>();
        foreach (var vote in votes.OrderBy(v => v.HeldAt).ThenBy(v => v.Id))
        {
            if (Read(vote.Wording) is not { } read)
            {
                continue;
            }

            var possible = vote.BillIds.Distinct().SelectMany(b => byBill[b])
                .Where(p => p.RegisteredOn <= vote.On && (vote.Stage != BillStage.Adoption || !consideredOn.TryGetValue(p.BillId, out var day) || p.RegisteredOn >= day))
                .Where(p => read.Authors.All(a => p.Authors.Any(n => IsNamed(a, n)))).ToList();
            // "ir kitų Seimo narių" is never a proposal of only those named; without it the wording may have left some out. One that is
            // not clear casts its doubt on every proposal of theirs.
            var exact = possible.Where(p => read.AndOthers ? p.Authors.Count > read.Authors.Count : p.Authors.Count == read.Authors.Count).ToList();
            var candidates = !read.Unclear && (read.AndOthers || exact.Count > 0) ? exact : possible;
            var documents = candidates.GroupBy(p => StenogramParts.DocumentId(p.Url) ?? p.Url, StringComparer.OrdinalIgnoreCase).Count();
            if (documents == 1)
            {
                // "antro pasiūlymo" with one proposal listed: another one is missing here, and this may be it.
                foreach (var p in candidates)
                {
                    Of(p.Id).Add((vote, read, read.Outcome is not null && !read.OneOfSeveral));
                }
            }
            else if (documents > 1)
            {
                var key = string.Join('|', candidates.Select(c => c.Id).Order());
                if (!several.TryGetValue(key, out var group))
                {
                    several[key] = group = (candidates.Select(c => c.Id).ToList(), documents, []);
                }

                group.Votes.Add((vote, read));
            }
        }

        // Which vote was on which cannot be told, but when there were as many as proposals and all ended alike, so did each proposal.
        foreach (var (ids, documents, group) in several.Values)
        {
            var alike = group.Count == documents && group.All(v => v.Read is { Outcome: not null, Part: null }) && group.DistinctBy(v => v.Read.Outcome).Count() == 1;
            foreach (var id in ids)
            {
                Of(id).Add((group[^1].Vote with { Id = 0 }, group[^1].Read, alike));
            }
        }

        return found;

        List<(AmendmentVote, ReadProposalVote, bool)> Of(Guid id) => found.TryGetValue(id, out var list) ? list : found[id] = [];
    }

    /// <summary>
    /// Whether the decisions settle a proposal for good (owner, 2026-12-23): the whole of it was taken into the bill, or was voted
    /// on at Priėmimas. One refused at Svarstymas can still be put to a vote at Priėmimas when a fifth of the MPs back it (the
    /// Seimas Statute, article 155 part 3), and a vote on a part says nothing of the rest.
    /// </summary>
    public static bool Settles(IEnumerable<ProposalDecisionFact> decisions) =>
        decisions.Any(d => d.Part is null && (d.AtAdoption || d.Outcome == ProposalOutcomes.Accepted));

    /// <summary>Whether "J. Petraičio" is Jonas Petraitis: the first name's initial, and the surname in the genitive.</summary>
    public static bool IsNamed(NamedAuthor named, string name)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(name);
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || char.ToUpperInvariant(words[0][0]) != named.Initial)
        {
            return false;
        }

        var (own, said) = (words[^1].Split('-'), named.Surname.Split('-'));
        return own.Length == said.Length && own.Zip(said).All(s => Genitives(s.First).Contains(s.Second, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The genitive forms a Lithuanian surname may have; one that is not declined stays as it is.</summary>
    private static IEnumerable<string> Genitives(string surname)
    {
        yield return surname;
        var lower = surname.ToLowerInvariant();
        string Stem(int cut) => surname[..^cut];
        if (lower.EndsWith("ius", StringComparison.Ordinal) || lower.EndsWith("us", StringComparison.Ordinal))
        {
            yield return Stem(2) + "aus";
        }
        else if (lower.EndsWith("as", StringComparison.Ordinal))
        {
            yield return Stem(2) + "o";
        }
        else if (lower.EndsWith("is", StringComparison.Ordinal) || lower.EndsWith("ys", StringComparison.Ordinal))
        {
            var stem = Stem(2);
            yield return stem + "io";
            yield return stem + "ies";
            if (stem.EndsWith('t'))
            {
                yield return stem[..^1] + "čio";
            }
            else if (stem.EndsWith('d'))
            {
                yield return stem[..^1] + "džio";
            }
        }
        else if (lower.EndsWith('a') || lower.EndsWith('ė'))
        {
            yield return lower.EndsWith('a') ? Stem(1) + "os" : surname + "s";
        }
    }

    private static List<NamedAuthor> Names(string text) =>
        Named().Matches(text).Select(m => new NamedAuthor(m.Value[0], m.Value[(m.Value.LastIndexOf('.') + 1)..].Trim())).ToList();

    /// <summary>"3 straipsnio" is "3 straipsnis".</summary>
    private static string Nominative(string part)
    {
        var text = Spaces().Replace(part.Trim(), " ");
        return text == "preambulės" ? "preambulė"
            : (text.StartsWith("naujo ", StringComparison.Ordinal) ? "naujas " + text[6..] : text).Replace("straipsnio", "straipsnis", false, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();
}
