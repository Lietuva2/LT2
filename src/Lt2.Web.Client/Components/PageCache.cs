namespace Lt2.Web.Client.Components;

/// <summary>
/// The answers one of the page's shared states (<c>MyBillState</c>, <c>CommentState</c>) keeps by bill number: the request
/// that carries each (still going, or answered), so the islands awaiting it share one request. A read that failed is not
/// kept (<see cref="SharedRead.Keeps"/>): the next island asks again. The state clears it when another page arrives
/// (<see cref="PageScope"/>).
/// </summary>
public sealed class PageCache<T>
    where T : class
{
    private readonly Dictionary<string, Task<T?>> _answers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The answer kept for <paramref name="key"/>, or a new shared read of it (<see cref="SharedRead.QuietAsync"/>).</summary>
    public Task<T?> GetAsync(string key, Func<Task<T?>> read)
    {
        if (_answers.TryGetValue(key, out var task) && SharedRead.Keeps(task))
        {
            return task;
        }

        return _answers[key] = SharedRead.QuietAsync(read);
    }

    /// <summary>Keeps an answer that arrived another way (another island brought it from the server).</summary>
    public void Set(string key, T answer) => _answers[key] = Task.FromResult<T?>(answer);

    /// <summary>Whether an answer is kept for <paramref name="key"/> (still going, or answered with a value).</summary>
    public bool Has(string key) => _answers.TryGetValue(key, out var task) && SharedRead.Keeps(task);

    /// <summary>The answers that have arrived with a value, by key.</summary>
    public Dictionary<string, T> Answered() =>
        _answers.Where(a => a.Value.IsCompletedSuccessfully && a.Value.Result is not null)
            .ToDictionary(a => a.Key, a => a.Value.Result!, StringComparer.OrdinalIgnoreCase);

    public void Remove(string key) => _answers.Remove(key);

    public void Clear() => _answers.Clear();
}
