using Npgsql;

namespace Lt2.Notifications.Alerts;

/// <summary>
/// A row of <c>notify.pulse</c>: when something that must happen again and again last did (design 9.4), and since when it fails.
/// No person.
/// </summary>
internal sealed class Pulse
{
    /// <summary>The outbox dispatcher's own row: a worker is looking for due emails.</summary>
    public const string Outbox = "outbox";

    /// <summary><see cref="Outbox"/> or one of <see cref="PulseNames"/>.</summary>
    public string Name { get; set; } = "";

    /// <summary>When it last did its work; null when it has not yet.</summary>
    public DateTimeOffset? GoodAt { get; set; }

    /// <summary>When the first of the failed runs in a row was; null after a good one.</summary>
    public DateTimeOffset? FailingSince { get; set; }

    /// <summary>How many runs in a row have failed.</summary>
    public int Failures { get; set; }
}

/// <summary>Writes <c>notify.pulse</c>, one statement each, for a job or a command that has the database and nothing else.</summary>
internal sealed class Pulses(NpgsqlDataSource dataSource, TimeProvider clock) : IPulses
{
    public Task GoodAsync(string name, CancellationToken cancellationToken) => WriteAsync(
        """
        INSERT INTO notify.pulse (name, good_at, failures) VALUES (@name, @now, 0)
        ON CONFLICT (name) DO UPDATE SET good_at = excluded.good_at, failing_since = NULL, failures = 0
        """,
        name,
        cancellationToken);

    public Task FailedAsync(string name, CancellationToken cancellationToken) => WriteAsync(
        """
        INSERT INTO notify.pulse AS p (name, failing_since, failures) VALUES (@name, @now, 1)
        ON CONFLICT (name) DO UPDATE SET failing_since = coalesce(p.failing_since, excluded.failing_since), failures = p.failures + 1
        """,
        name,
        cancellationToken);

    public Task ForgetAsync(string name, CancellationToken cancellationToken) =>
        WriteAsync("DELETE FROM notify.pulse WHERE name = @name", name, cancellationToken);

    private async Task WriteAsync(string sql, string name, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("name", name);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
