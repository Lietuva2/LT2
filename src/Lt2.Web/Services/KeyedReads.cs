namespace Lt2.Web.Services;

/// <summary>Registering a request's shared reads over a module's own service.</summary>
internal static class KeyedReads
{
    /// <summary>Replaces the last registration of <typeparamref name="TService"/> with <paramref name="decorate"/> over it, same lifetime.</summary>
    public static void Decorate<TService>(IServiceCollection services, Func<IServiceProvider, TService, TService> decorate)
        where TService : class
    {
        var registered = services.Last(d => d.ServiceType == typeof(TService));
        services.Remove(registered);
        services.Add(ServiceDescriptor.Describe(typeof(TService), provider => decorate(provider, Inner<TService>(provider, registered)), registered.Lifetime));
    }

    private static TService Inner<TService>(IServiceProvider provider, ServiceDescriptor registered)
        where TService : class =>
        registered.ImplementationFactory is { } factory ? (TService)factory(provider)
        : registered.ImplementationInstance is TService instance ? instance
        : (TService)ActivatorUtilities.CreateInstance(provider, registered.ImplementationType!);
}

/// <summary>
/// Values read once per key in a request (design 9.5): the first read of a key serves every later ask in the same GET or HEAD
/// request, whether one key or many are asked for; the keys not read yet are read together. A shared read runs with the
/// request's own cancellation, and each asker waits with its own, so one caller giving up never cancels the read for the
/// others; a read that failed or was cancelled is read again by the next asker. A key the source has no value for is kept as
/// missing. <see cref="Shares"/> is false for any other request: the caller then reads afresh. Kept by a scoped service, so
/// nothing outlives the request.
/// </summary>
internal sealed class KeyedReads<T>(IHttpContextAccessor accessor)
    where T : class
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, Task<T?>> reads = new(StringComparer.Ordinal);

    /// <summary>Whether this request shares its reads: a GET or HEAD.</summary>
    public bool Shares => RequestCancellation.Applies(accessor.HttpContext);

    private CancellationToken Aborted => accessor.HttpContext?.RequestAborted ?? CancellationToken.None;

    /// <summary>One key's value, shared when the request shares its reads.</summary>
    public Task<T?> OneAsync(string key, Func<string, CancellationToken, Task<T?>> read, CancellationToken cancellationToken)
    {
        if (!Shares)
        {
            return read(key, cancellationToken);
        }

        Task<T?> shared;
        lock (gate)
        {
            if (!Usable(key, out shared))
            {
                shared = read(key, Aborted);
                reads[key] = shared;
            }
        }

        return cancellationToken.CanBeCanceled ? shared.WaitAsync(cancellationToken) : shared;
    }

    /// <summary>The values of the given keys that have one; call only when <see cref="Shares"/>.</summary>
    public async Task<Dictionary<string, T>> ManyAsync(
        IReadOnlyCollection<string> keys, Func<List<string>, CancellationToken, Task<IReadOnlyDictionary<string, T>>> readMissing, CancellationToken cancellationToken)
    {
        var waits = new Dictionary<string, Task<T?>>(StringComparer.Ordinal);
        lock (gate)
        {
            var missing = new List<string>();
            foreach (var key in keys.Distinct(StringComparer.Ordinal))
            {
                if (Usable(key, out var read))
                {
                    waits[key] = read;
                }
                else
                {
                    missing.Add(key);
                }
            }

            if (missing.Count > 0)
            {
                var batch = readMissing(missing, Aborted);
                foreach (var key in missing)
                {
                    reads[key] = waits[key] = PickAsync(batch, key);
                }
            }
        }

        var found = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var (key, wait) in waits)
        {
            if (await (cancellationToken.CanBeCanceled ? wait.WaitAsync(cancellationToken) : wait) is { } value)
            {
                found[key] = value;
            }
        }

        return found;
    }

    private bool Usable(string key, out Task<T?> read) =>
        reads.TryGetValue(key, out read!) && !read.IsFaulted && !read.IsCanceled;

    private static async Task<T?> PickAsync(Task<IReadOnlyDictionary<string, T>> batch, string key) =>
        (await batch).GetValueOrDefault(key);
}
