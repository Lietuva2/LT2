using Lt2.Appeals;
using Lt2.Audit;
using Lt2.Identity;
using Lt2.Notifications;
using Lt2.Parliament;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Lt2.DemoData;

/// <summary>
/// The product modules as the demonstration data uses them: registered as the worker registers them, on the migrator's
/// connection, so every read goes through a module's interface and every write through the module's own model and rules
/// (no copy of a rule in SQL here). The clock is the caller's, and can be set back for one step (<see cref="At"/>): the
/// invented data is dated in the past, and a module's rule that reads "now" (the closing counts, a new record's opening)
/// then reads that moment.
/// </summary>
public sealed class DemoModules : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly DemoClock _clock;

    private DemoModules(ServiceProvider provider, DemoClock clock)
    {
        _provider = provider;
        _clock = clock;
    }

    /// <summary>The clock the modules read: the caller's, unless <see cref="At"/> holds it at a moment.</summary>
    public TimeProvider Clock => _clock;

    public static DemoModules Open(string connectionString, TimeProvider? clock = null)
    {
        var demoClock = new DemoClock(clock ?? TimeProvider.System);
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddMemoryCache();
        services.AddSingleton<TimeProvider>(demoClock);
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddNotificationsModule(configuration);
        services.AddAuditModule();
        services.AddIdentityMaintenance();
        services.AddIdentityDirectory();
        services.AddParliamentModule();
        services.AddAppealsModule();
        return new DemoModules(services.BuildServiceProvider(), demoClock);
    }

    /// <summary>A scope of its own for one step; module services and contexts are taken from it.</summary>
    public AsyncServiceScope Scope() => _provider.CreateAsyncScope();

    /// <summary>A singleton or a service from a scope of its own that the caller disposes.</summary>
    internal static T Get<T>(AsyncServiceScope scope)
        where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>The modules' clock reads <paramref name="moment"/> until the result is disposed.</summary>
    public IDisposable At(DateTimeOffset moment) => _clock.Hold(moment);

    public ValueTask DisposeAsync() => _provider.DisposeAsync();

    private sealed class DemoClock(TimeProvider inner) : TimeProvider
    {
        private DateTimeOffset? _held;

        public override DateTimeOffset GetUtcNow() => _held ?? inner.GetUtcNow();

        public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;

        public IDisposable Hold(DateTimeOffset moment)
        {
            var before = _held;
            _held = moment;
            return new Release(() => _held = before);
        }

        private sealed class Release(Action release) : IDisposable
        {
            public void Dispose() => release();
        }
    }
}
