using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>
/// The bills' catalogue (<see cref="IBillCatalogue"/>, Parliament) as one request reads it (design 9.5), as
/// <see cref="RecordOfRequest"/> does for a bill's record: while the server renders a bill's page, the page, its islands and
/// the Appeals and Notifications modules each ask for the same bill, its final vote and its decision, and the first read of
/// each bill serves the others, also between a read of one bill and one of many (the facts, the final votes). Scoped, so nothing is kept between
/// requests. Only a GET or HEAD request shares its reads (the import, which changes the catalogue, runs in the worker); any
/// other request reads afresh each time (<see cref="KeyedReads{T}"/>). The reads that list (<see cref="IBillCatalogue.ActiveAsync"/>,
/// <see cref="IBillCatalogue.AllAsync"/>) and the votes' details are passed through.
/// </summary>
internal sealed class CatalogueOfRequest(IBillCatalogue catalogue, IHttpContextAccessor accessor) : IBillCatalogue
{
    private readonly KeyedReads<BillFacts> facts = new(accessor);
    private readonly KeyedReads<BillFinalVote> finals = new(accessor);
    private readonly KeyedReads<BillDecision> decisions = new(accessor);

    /// <summary>Registers the decorator over the catalogue the Parliament module registered.</summary>
    public static void Register(IServiceCollection services) =>
        KeyedReads.Decorate<IBillCatalogue>(services, (provider, inner) => new CatalogueOfRequest(inner, provider.GetRequiredService<IHttpContextAccessor>()));

    public Task<BillFacts?> FindAsync(string number, CancellationToken cancellationToken) =>
        facts.OneAsync(Key(number), (n, ct) => catalogue.FindAsync(n, ct), cancellationToken);

    public Task<BillFinalVote?> FinalVoteAsync(string number, CancellationToken cancellationToken) =>
        finals.OneAsync(Key(number), (n, ct) => catalogue.FinalVoteAsync(n, ct), cancellationToken);

    public async Task<IReadOnlyDictionary<string, BillFinalVote>> FinalVotesAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken) =>
        finals.Shares
            ? (await finals.ManyAsync(numbers.Select(Key).ToList(), (missing, ct) => catalogue.FinalVotesAsync(missing, ct), cancellationToken))
                .ToDictionary(f => f.Key, f => f.Value, StringComparer.OrdinalIgnoreCase)
            : await catalogue.FinalVotesAsync(numbers, cancellationToken);

    public async Task<IReadOnlyDictionary<string, BillFacts>> FindManyAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken) =>
        facts.Shares
            ? (await facts.ManyAsync(numbers.Select(Key).ToList(), (missing, ct) => catalogue.FindManyAsync(missing, ct), cancellationToken))
                .ToDictionary(f => f.Value.Number, f => f.Value, StringComparer.OrdinalIgnoreCase)
            : await catalogue.FindManyAsync(numbers, cancellationToken);

    public async Task<IReadOnlyDictionary<string, BillDecision>> DecisionsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken) =>
        decisions.Shares
            ? await decisions.ManyAsync(numbers.Select(Key).ToList(), (missing, ct) => catalogue.DecisionsAsync(missing, ct), cancellationToken)
            : await catalogue.DecisionsAsync(numbers, cancellationToken);

    public Task<IReadOnlyList<BillFacts>> AllAsync(CancellationToken cancellationToken) => catalogue.AllAsync(cancellationToken);

    public Task<IReadOnlyList<BillFacts>> ActiveAsync(CancellationToken cancellationToken) => catalogue.ActiveAsync(cancellationToken);

    public Task<IReadOnlyDictionary<string, DateOnly>> RegisteredSinceAsync(DateOnly since, CancellationToken cancellationToken) =>
        catalogue.RegisteredSinceAsync(since, cancellationToken);

    public Task<IReadOnlyList<StageVoteFacts>> StageResultsAsync(IReadOnlyCollection<string> numbers, DateTimeOffset since, CancellationToken cancellationToken) =>
        catalogue.StageResultsAsync(numbers, since, cancellationToken);

    public Task<IReadOnlyDictionary<string, StageVoteFacts>> LatestStageResultsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken) =>
        catalogue.LatestStageResultsAsync(numbers, cancellationToken);

    public Task<IReadOnlyDictionary<long, string>> ChoicesAsync(long voteId, IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken) =>
        catalogue.ChoicesAsync(voteId, seimasPersonIds, cancellationToken);

    public Task<IReadOnlyDictionary<long, IReadOnlyDictionary<long, string>>> ChoicesAsync(
        IReadOnlyCollection<long> voteIds, IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken) =>
        catalogue.ChoicesAsync(voteIds, seimasPersonIds, cancellationToken);

    /// <summary>Bill numbers as the catalogue looks them up (it reads them in this form too).</summary>
    private static string Key(string number) => number.Trim().ToUpperInvariant();
}
