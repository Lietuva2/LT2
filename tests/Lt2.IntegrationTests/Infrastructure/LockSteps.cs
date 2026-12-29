using Npgsql;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// Two requests at one moment, without a sleep: the test holds a lock in a transaction of its own, starts the requests, sees them wait
/// in <c>pg_locks</c>, and lets go.
/// </summary>
public static class LockSteps
{
    /// <summary>Runs <paramref name="sql"/>, which takes the lock, in a transaction that stays open until <see cref="Held.ReleaseAsync"/>.</summary>
    public static async Task<Held> HoldAsync(this DatabaseFixture database, string sql, params (string Name, object Value)[] parameters)
    {
        var connection = new NpgsqlConnection(database.AdminConnectionString);
        await connection.OpenAsync();
        var held = new Held(connection, await connection.BeginTransactionAsync());
        await held.ExecuteAsync(sql, parameters);
        return held;
    }

    /// <summary>Holds the advisory lock the product takes under <paramref name="key"/>.</summary>
    public static Task<Held> HoldLockAsync(this DatabaseFixture database, string key) =>
        database.HoldAsync("SELECT pg_advisory_xact_lock(hashtextextended(@k, 0))", ("k", key));

    /// <summary>
    /// Waits until <paramref name="count"/> requests wait for the advisory lock of <paramref name="key"/>, or <paramref name="request"/>
    /// is answered (it did not wait: what the test then asserts says so).
    /// </summary>
    public static Task WaitingForLockAsync(this DatabaseFixture database, string key, Task request, int count = 1) =>
        WaitingAsync(
            () => database.ScalarAsync<long>(
                "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND ((classid::bigint << 32) | objid::bigint) = hashtextextended(@k, 0)", ("k", key)),
            request, count);

    /// <summary>Waits until <paramref name="count"/> requests wait for the table, given with its schema, or <paramref name="request"/> is answered.</summary>
    public static Task WaitingForTableAsync(this DatabaseFixture database, string table, Task request, int count = 1) =>
        WaitingAsync(
            () => database.ScalarAsync<long>("SELECT count(*) FROM pg_locks WHERE locktype = 'relation' AND NOT granted AND relation = CAST(@t AS regclass)", ("t", table)),
            request, count);

    /// <summary>
    /// Waits until <paramref name="count"/> of the database's sessions wait for a lock of any kind, or <paramref name="request"/> is
    /// answered: for a check that must see the two meet whichever lock keeps them apart.
    /// </summary>
    public static Task WaitingForAnyLockAsync(this DatabaseFixture database, Task request, int count = 1) =>
        WaitingAsync(() => database.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'"), request, count);

    private static async Task WaitingAsync(Func<Task<long>> waiting, Task request, int count)
    {
        for (var waited = 0; waited < 200 && !request.IsCompleted; waited++)
        {
            if (await waiting() >= count)
            {
                return;
            }

            await Task.Delay(50);
        }

        request.IsCompleted.ShouldBeTrue("the request neither waits for the lock nor is answered");
    }

    /// <summary>What <see cref="HoldAsync"/> holds; disposed without a release, it is rolled back.</summary>
    public sealed class Held(NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
    {
        /// <summary>Runs <paramref name="sql"/> in the transaction that holds the lock.</summary>
        public async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
        {
#pragma warning disable CA2100 // Fixed SQL of the test.
            await using var command = new NpgsqlCommand(sql, connection, transaction);
#pragma warning restore CA2100
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Commits what was run and lets the requests go on.</summary>
        public Task ReleaseAsync() => transaction.CommitAsync();

        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
