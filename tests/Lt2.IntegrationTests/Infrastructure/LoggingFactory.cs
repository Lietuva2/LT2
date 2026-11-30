using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>The web application with every log line, from Debug up, collected (EF Core's SQL included).</summary>
public sealed class LoggingFactory(DatabaseFixture database, CollectingSink sink) : Lt2Factory(database)
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Serilog:MinimumLevel:Default", "Debug");
        builder.UseSetting("Serilog:MinimumLevel:Override:Microsoft", "Debug");
        builder.UseSetting("Serilog:MinimumLevel:Override:Microsoft.AspNetCore", "Debug");
        builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(sink));
    }
}

/// <summary>
/// The run's one <see cref="LoggingFactory"/> (a host per test was slow): <see cref="Take"/> empties its memory cache and
/// returns it with the lines it logs from then on, so a test reads only what its own requests logged.
/// </summary>
public static class SharedLogging
{
    private static readonly CollectingSink Sink = new();
    private static readonly Lock Gate = new();
    private static SharedFactory<LoggingFactory>? _shared;

    public static (LoggingFactory Factory, LogWindow Log) Take(DatabaseFixture database)
    {
        lock (Gate)
        {
            _shared ??= new SharedFactory<LoggingFactory>(() => new LoggingFactory(database, Sink));
        }

        var factory = _shared.Take();
        return (factory, new LogWindow(Sink, Sink.Count));
    }
}

/// <summary>The lines a sink collected from a moment on.</summary>
public sealed class LogWindow(CollectingSink sink, int from)
{
    public List<string> Lines => sink.LinesFrom(from);
}

/// <summary>Every Serilog event as one line: the rendered message, its properties and its exception.</summary>
public sealed class CollectingSink : ILogEventSink
{
    private readonly List<string> _lines = [];

    public int Count
    {
        get
        {
            lock (_lines)
            {
                return _lines.Count;
            }
        }
    }

    public List<string> LinesFrom(int from)
    {
        lock (_lines)
        {
            return [.. _lines.Skip(from)];
        }
    }

    public List<string> Lines
    {
        get
        {
            lock (_lines)
            {
                return [.. _lines];
            }
        }
    }

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        var properties = string.Join(" ", logEvent.Properties.Select(p => $"{p.Key}={p.Value}"));
        lock (_lines)
        {
            _lines.Add(logEvent.RenderMessage(System.Globalization.CultureInfo.InvariantCulture) + " " + properties + " " + logEvent.Exception);
        }
    }
}
