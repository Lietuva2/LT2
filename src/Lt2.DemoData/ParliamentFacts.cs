using Lt2.Parliament;
using Lt2.SharedKernel;

namespace Lt2.DemoData;

/// <summary>A bill's final vote (design 8.1), with the Seimas's numbers (null numbers while its result is not read).</summary>
public sealed record AdoptionVote(string BillNumber, string Title, long VoteId, DateTimeOffset HeldAt, SeimasVoteNumbers Numbers);

/// <summary>
/// What the demonstration reads of the parliament data, all through the Parliament module's interfaces: the bill catalogue
/// (whose final vote is the one rule of design 8.1), the MP directory (whose sitting MPs with an official address are the
/// one definition of design 8.5.1, and whose sitting days the summaries use) and the bill page's query.
/// </summary>
internal static class ParliamentFacts
{
    public static async Task<string?> TitleAsync(DemoModules modules, string number, CancellationToken ct)
    {
        await using var scope = modules.Scope();
        return (await DemoModules.Get<IBillCatalogue>(scope).FindAsync(number, ct))?.Title;
    }

    /// <summary>The bill's e-seimas address, or null.</summary>
    public static async Task<string?> AddressAsync(DemoModules modules, string number, CancellationToken ct)
    {
        await using var scope = modules.Scope();
        return (await DemoModules.Get<IParliamentQueries>(scope).BillAsync(number, ct))?.ESeimasUrl;
    }

    /// <summary>The bill's final vote with the Seimas's numbers, or null while it has none.</summary>
    public static async Task<AdoptionVote?> FinalVoteAsync(DemoModules modules, string number, CancellationToken ct)
    {
        await using var scope = modules.Scope();
        var bills = DemoModules.Get<IBillCatalogue>(scope);
        if (await bills.FindAsync(number, ct) is not { } bill || await bills.FinalVoteAsync(number, ct) is not { } final)
        {
            return null;
        }

        var facts = (await bills.StageResultsAsync([bill.Number], final.HeldAt, ct)).FirstOrDefault(v => v.VoteId == final.VoteId);
        return new AdoptionVote(bill.Number, bill.Title, final.VoteId, final.HeldAt, Numbers(facts));
    }

    /// <summary>Of the given bill numbers, the active ones (no final vote), with their official titles.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> ActiveAsync(DemoModules modules, IReadOnlyCollection<string> numbers, CancellationToken ct)
    {
        await using var scope = modules.Scope();
        var wanted = numbers.ToHashSet(StringComparer.Ordinal);
        return (await DemoModules.Get<IBillCatalogue>(scope).ActiveAsync(ct)).Where(b => wanted.Contains(b.Number))
            .ToDictionary(b => b.Number, b => b.Title, StringComparer.Ordinal);
    }

    /// <summary>The bills whose final vote was held in [<paramref name="from"/>, <paramref name="to"/>), oldest first.</summary>
    public static async Task<IReadOnlyList<AdoptionVote>> FinalVotesAsync(DemoModules modules, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        await using var scope = modules.Scope();
        var bills = DemoModules.Get<IBillCatalogue>(scope);
        var all = (await bills.AllAsync(ct)).ToDictionary(b => b.Number, StringComparer.Ordinal);
        var since = (await bills.StageResultsAsync(all.Keys.ToList(), from, ct)).ToLookup(v => v.BillNumber, StringComparer.Ordinal);
        var votes = new List<AdoptionVote>();
        foreach (var candidate in since)
        {
            // Only a bill with a stage result since then can have its final vote since then; the catalogue says which is final.
            if (await bills.FinalVoteAsync(candidate.Key, ct) is { } final && final.HeldAt >= from && final.HeldAt < to
                && all.TryGetValue(candidate.Key, out var bill))
            {
                votes.Add(new AdoptionVote(bill.Number, bill.Title, final.VoteId, final.HeldAt, Numbers(candidate.FirstOrDefault(v => v.VoteId == final.VoteId))));
            }
        }

        return votes.OrderBy(v => v.HeldAt).ThenBy(v => v.BillNumber, StringComparer.Ordinal).ToList();
    }

    /// <summary>The Vilnius days with a Seimas sitting in [<paramref name="from"/>, <paramref name="to"/>], as the summaries see them.</summary>
    public static async Task<IReadOnlyList<DateOnly>> SittingDaysAsync(DemoModules modules, DateOnly from, DateOnly to, CancellationToken ct)
    {
        await using var scope = modules.Scope();
        return await DemoModules.Get<IMpDirectory>(scope).SittingDaysAsync(from, to, ct);
    }

    /// <summary>The sitting MPs a summary goes to (those with an official address, design 8.4): profile address and Seimas identifier.</summary>
    public static async Task<IReadOnlyList<(string Slug, long SeimasPersonId)>> SummaryRecipientsAsync(DemoModules modules, CancellationToken ct)
    {
        await using var scope = modules.Scope();
        return (await DemoModules.Get<IMpDirectory>(scope).SittingMpsAsync(ct)).Where(m => m.HasOfficialAddress)
            .Select(m => (m.Slug, m.SeimasPersonId)).OrderBy(m => m.Slug, StringComparer.Ordinal).ToList();
    }

    private static SeimasVoteNumbers Numbers(StageVoteFacts? facts) =>
        facts is null
            ? new SeimasVoteNumbers(false, null, null, null)
            : new SeimasVoteNumbers(facts.IsConsensus, facts.HasResult ? facts.For : null, facts.HasResult ? facts.Against : null, facts.HasResult ? facts.Abstain : null);
}
