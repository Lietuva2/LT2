using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Analytics;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Digests;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Meta;
using Lt2.Api.Contracts.Mps;
using Lt2.Api.Contracts.Organisations;
using Lt2.Api.Contracts.Parliament;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Lt2.Web.Services;

/// <summary>
/// The shared reads (design 9.5): what a public page reads that is the same for everyone (a bill, its counts, arguments and
/// comments, the lists, the votes), kept <see cref="SharedReadsOptions.Seconds"/> in this process and given to every page
/// rendered meanwhile, a member's included, whose page the visitors' copy (<see cref="VisitorCache"/>) can never answer. What
/// is the caller's own (their side, marks, follows, "Mano") is never here: only the reads on <see cref="Methods"/> are, none of
/// which looks at who asks (<c>SharedReadsTests</c> checks it), and not with <c>mine</c>. Kept by the pages' in-process clients
/// (<see cref="RequestCancellationProxy{TApi}"/>), so an API request and a write always read the database.
/// <para>
/// A write through the API ends at once what it may have changed (<see cref="VisitorCache.Eviction"/>): a member who takes a
/// side sees the totals with it. An answer counts from the moment its read <em>started</em>, so a read that was under way
/// during a write is not kept. What the worker changes shows within the seconds.
/// </para>
/// </summary>
internal sealed class SharedReads(IOptions<SharedReadsOptions> options) : IDisposable
{
    /// <summary>The most answers kept at once; the oldest go first.</summary>
    private const int MostKept = 1000;

    /// <summary>The public reads, by client. A read is added here only when its answer never depends on who asks.</summary>
    public static readonly IReadOnlyDictionary<Type, IReadOnlySet<string>> Methods = new Dictionary<Type, IReadOnlySet<string>>
    {
        [typeof(IParliamentApi)] = Names(
            nameof(IParliamentApi.GetCurrentTermAsync), nameof(IParliamentApi.GetMpsAsync), nameof(IParliamentApi.GetMpAsync), nameof(IParliamentApi.GetMpVotesAsync),
            nameof(IParliamentApi.GetFactionsAsync), nameof(IParliamentApi.GetFactionAsync), nameof(IParliamentApi.GetCommitteesAsync), nameof(IParliamentApi.GetCommitteeAsync),
            nameof(IParliamentApi.GetBillsAsync), nameof(IParliamentApi.GetBillAsync), nameof(IParliamentApi.GetBillProposalsAsync), nameof(IParliamentApi.GetBillDebatesAsync),
            nameof(IParliamentApi.GetBillMpsAsync),
            nameof(IParliamentApi.GetMpProposalsAsync),
            nameof(IParliamentApi.GetVotesAsync), nameof(IParliamentApi.GetVoteAsync)),
        [typeof(IMetaApi)] = Names(nameof(IMetaApi.GetImportsAsync), nameof(IMetaApi.GetImportLogAsync)),
        [typeof(IProposalsApi)] = Names(nameof(IProposalsApi.GetProposalsAsync)),
        [typeof(IAppealsApi)] = Names(
            nameof(IAppealsApi.GetRulesAsync), nameof(IAppealsApi.GetAppealsAsync), nameof(IAppealsApi.GetRecordAsync), nameof(IAppealsApi.GetRecordDescriptionAsync),
            nameof(IAppealsApi.GetSimilarAsync),
            nameof(IAppealsApi.GetReasonsAsync), nameof(IAppealsApi.GetReasonAsync), nameof(IAppealsApi.GetHistoryAsync)),
        [typeof(ICommentsApi)] = Names(nameof(ICommentsApi.GetThreadAsync), nameof(ICommentsApi.GetThreadsAsync), nameof(ICommentsApi.GetPlaceAsync)),
        [typeof(IOrganisationsApi)] = Names(
            nameof(IOrganisationsApi.GetOrganisationsAsync), nameof(IOrganisationsApi.GetProfileAsync), nameof(IOrganisationsApi.GetOnBillAsync)),
        [typeof(IMpResponsesApi)] = Names(nameof(IMpResponsesApi.GetOnBillAsync), nameof(IMpResponsesApi.GetOfMpAsync)),
        [typeof(IProfilesApi)] = Names(nameof(IProfilesApi.GetMemberAsync), nameof(IProfilesApi.GetTextsAsync)),
        [typeof(IFollowsApi)] = Names(nameof(IFollowsApi.GetBillFollowersAsync)),
        [typeof(IDigestsApi)] = Names(
            nameof(IDigestsApi.GetDigestsAsync), nameof(IDigestsApi.GetRulesAsync), nameof(IDigestsApi.GetSendingAsync), nameof(IDigestsApi.GetDigestAsync),
            nameof(IDigestsApi.GetRecordDigestsAsync), nameof(IDigestsApi.GetRecordNextDigestAsync), nameof(IDigestsApi.GetIntroductionAsync)),
        [typeof(IAnalyticsApi)] = Names(nameof(IAnalyticsApi.GetAsync)),
    };

    private readonly TimeSpan _lifetime = TimeSpan.FromSeconds(Math.Max(0, options.Value.Seconds));
    private readonly MemoryCache _kept = new(new MemoryCacheOptions { SizeLimit = MostKept });

    /// <summary>When the last write ended everything, the last one ended what names no bill, and each bill's own last one.</summary>
    private readonly ConcurrentDictionary<string, long> _billEnded = new(StringComparer.OrdinalIgnoreCase);
    private long _allEnded;
    private long _unnamedEnded;

    /// <summary>Whether <paramref name="method"/> of <paramref name="api"/> is a public read.</summary>
    public static bool IsShared(Type api, MethodInfo method) => Methods.TryGetValue(api, out var names) && names.Contains(method.Name);

    /// <summary>
    /// The place one call's answer is kept at, with the bill its address names (the parameter <c>number</c>); null when it is not
    /// kept: switched off, or the caller's own list (<c>mine</c>).
    /// </summary>
    public Place? PlaceOf(MethodInfo method, IReadOnlyList<ParameterInfo> parameters, object?[] arguments)
    {
        if (_lifetime == TimeSpan.Zero)
        {
            return null;
        }

        string? bill = null;
        var told = new object?[parameters.Count];
        for (var i = 0; i < parameters.Count; i++)
        {
            switch (parameters[i].Name, arguments[i])
            {
                case ("mine", true): return null;
                case (_, CancellationToken): continue;
                case ("number", string number): bill = number; break;
            }

            told[i] = arguments[i];
        }

        return new Place($"{method.DeclaringType!.Name}.{method.Name}{JsonSerializer.Serialize(told)}", bill, Stopwatch.GetTimestamp());
    }

    /// <summary>The kept answer, a finished task, or null.</summary>
    public object? Find(Place place) => _kept.TryGetValue(place.Key, out Answer? answer) && Holds(place.Bill, answer!.ReadAt) ? answer.Task : null;

    /// <summary>Waits for a read and keeps its answer, if it is one and no write ended it meanwhile.</summary>
    public async Task<T> KeepAsync<T>(Place place, Task<T> read)
    {
        var answer = await read;
        if (answer is ApiResult { IsSuccess: true } && Holds(place.Bill, place.AskedAt))
        {
            using var entry = _kept.CreateEntry(place.Key);
            entry.AbsoluteExpirationRelativeToNow = _lifetime;
            entry.Size = 1;
            entry.Value = new Answer(read, place.AskedAt);
        }

        return answer;
    }

    /// <summary>A write that may have changed anything.</summary>
    public void EndAll() => Volatile.Write(ref _allEnded, Stopwatch.GetTimestamp());

    /// <summary>A write about one bill: what is read by its number, and what names no bill (the lists, the discussions).</summary>
    public void EndBill(string number)
    {
        var now = Stopwatch.GetTimestamp();
        _billEnded[number] = now;
        Volatile.Write(ref _unnamedEnded, now);
    }

    public void Dispose() => _kept.Dispose();

    private bool Holds(string? bill, long readAt) =>
        readAt > Volatile.Read(ref _allEnded) && readAt > (bill is null ? Volatile.Read(ref _unnamedEnded) : _billEnded.GetValueOrDefault(bill));

    private static HashSet<string> Names(params string[] names) => new(names, StringComparer.Ordinal);

    /// <summary>Where an answer is kept: the read with what it was asked, the bill it names, and when it was asked.</summary>
    internal sealed record Place(string Key, string? Bill, long AskedAt);

    private sealed record Answer(Task Task, long ReadAt);
}

/// <summary>How long the shared reads are kept (design 9.5; 5 s, 0 turns them off); an option of the host.</summary>
internal sealed class SharedReadsOptions
{
    public const string Section = "SharedReads";

    public int Seconds { get; set; } = 5;
}
