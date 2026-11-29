using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// The application with the site's public address configured, as every deployment has it (design 5.6), and a security
/// contact (design 6.7). One for the run (<see cref="ApiTest.SiteHost"/>): the factory without them stays the shared one, since
/// the address adds links to every email.
/// </summary>
public sealed class SiteFactory(DatabaseFixture database) : Lt2Factory(database)
{
    public const string Address = "https://lt2.test";

    public const string SecurityContact = "mailto:sauga@lt2.test";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Site:Address", Address);
        builder.UseSetting("Site:SecurityContact", SecurityContact);
    }
}

/// <summary>
/// A host of another configuration, started once for the run instead of once for each test that needs it. A test takes it
/// through <see cref="Take"/>, which empties the host's memory cache first, so the test reads settings and pages as a
/// host started for it would: another host may have changed them while this one kept its copy.
/// </summary>
public sealed class SharedFactory<T>(Func<T> create)
    where T : Lt2Factory
{
    private readonly Lock _gate = new();
    private T? _factory;

    public T Take()
    {
        T factory;
        lock (_gate)
        {
            factory = _factory ??= create();
        }

        factory.ForgetCaches();
        return factory;
    }
}

public static class FactoryCaches
{
    /// <summary>Empties the host's shared memory cache (settings, parliament pages, sign-in state kept in memory).</summary>
    public static void ForgetCaches(this Lt2Factory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (factory.Services.GetService<IMemoryCache>() is MemoryCache cache)
        {
            cache.Clear();
        }
    }
}
