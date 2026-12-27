using Lt2.Notifications.Follows;

namespace Lt2.Notifications.Rhythm;

/// <summary>
/// One run of the follow job, as the kinds share it: the moment, and what the run has read once and may read again. A run
/// records and then makes up to four passes (design 8.24); the same bills, agenda dates, votes, closes, statements, answers,
/// profiles and MPs are read for each, so each read is made once per run and reused by every later pass and kind. What
/// the run reads is as of its first read: a run is one moment (<see cref="Now"/>).
/// </summary>
internal sealed class NoticeRun(DateTimeOffset now)
{
    private readonly Dictionary<string, object> reads = new(StringComparer.Ordinal);

    public DateTimeOffset Now => now;

    /// <summary>The people's switches and choices, read for the people the run's passes have found (null: no row, the defaults).</summary>
    internal Dictionary<Guid, NoticeSetting?> Settings { get; } = [];

    /// <summary>The devices of the people the phone pass has found (design 8.34); empty for someone with none.</summary>
    internal Dictionary<Guid, IReadOnlyList<Phone>> Phones { get; } = [];

    /// <summary>A read with no arguments that vary within a run (<paramref name="read"/> names it), made the first time it is asked for.</summary>
    public async Task<T> OnceAsync<T>(string read, Func<Task<T>> fetch)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(fetch);
        if (reads.TryGetValue(read, out var held))
        {
            return (T)held;
        }

        var value = await fetch();
        reads[read] = value;
        return value;
    }

    /// <summary>
    /// A read by keys (<paramref name="read"/> names it): only the keys not asked for before in this run are fetched; a key the
    /// read did not find stays not found. The answer has the found ones of <paramref name="keys"/>.
    /// </summary>
    public async Task<IReadOnlyDictionary<TKey, TValue>> ManyAsync<TKey, TValue>(
        string read, IReadOnlyCollection<TKey> keys, Func<IReadOnlyCollection<TKey>, Task<IReadOnlyDictionary<TKey, TValue>>> fetch)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(fetch);
        var held = (Dictionary<TKey, (bool Found, TValue? Value)>)(reads.TryGetValue(read, out var h) ? h : reads[read] = new Dictionary<TKey, (bool Found, TValue? Value)>());
        var missing = keys.Where(k => !held.ContainsKey(k)).Distinct().ToList();
        if (missing.Count > 0)
        {
            var found = await fetch(missing);
            foreach (var key in missing)
            {
                held[key] = found.TryGetValue(key, out var value) ? (true, value) : (false, default);
            }
        }

        var answer = new Dictionary<TKey, TValue>();
        foreach (var key in keys)
        {
            if (held[key] is (true, var value))
            {
                answer[key] = value!;
            }
        }

        return answer;
    }

    /// <summary>
    /// A read of what happened in [<paramref name="from"/>, the run's end) (<paramref name="read"/> names it): fetched again only
    /// when <paramref name="from"/> is earlier than every window read before; the answer is what falls in the window asked for.
    /// </summary>
    public async Task<IReadOnlyList<T>> SinceAsync<T>(
        string read, DateTimeOffset from, Func<DateTimeOffset, Task<IReadOnlyList<T>>> fetch, Func<T, DateTimeOffset> at)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(at);
        if (reads.TryGetValue(read, out var h) && h is Window<T> window && window.From <= from)
        {
            return window.From == from ? window.Items : window.Items.Where(i => at(i) >= from).ToList();
        }

        var items = await fetch(from);
        reads[read] = new Window<T>(from, items);
        return items;
    }

    private sealed record Window<T>(DateTimeOffset From, IReadOnlyList<T> Items);
}

/// <summary>A device a person turned notifications on in (design 8.34), as a run needs it: which, and since when.</summary>
internal sealed record Phone(string DeviceId, DateTimeOffset AddedAt);
