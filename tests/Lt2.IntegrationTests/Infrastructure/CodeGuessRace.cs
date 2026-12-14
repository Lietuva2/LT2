using Npgsql;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// Parallel guesses at one code (design 6.2, five attempts; 6.8, limits hold under parallel requests). The test holds a lock on
/// the code's row, so a guess that has compared its code stops there, waiting to count its attempt; every other guess waits
/// somewhere before it. Once all of them wait, the count of those at the row is how many were compared before any attempt counted.
/// </summary>
public static class CodeGuessRace
{
    /// <summary>
    /// Locks the rows <paramref name="lockSql"/> selects (a <c>SELECT … FOR UPDATE</c>), sends <paramref name="count"/> guesses at
    /// once, and answers how many compared their code before the first attempt could be counted, and the answers once released.
    /// </summary>
    public static async Task<(int Compared, HttpResponseMessage[] Answers)> RunAsync(
        DatabaseFixture database, string lockSql, (string Name, object Value) parameter, int count, Func<Task<HttpResponseMessage>> guess)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(guess);
        await using var connection = new NpgsqlConnection(database.AdminConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
#pragma warning disable CA2100 // Fixed SQL of the test.
        await using (var hold = new NpgsqlCommand(lockSql, connection, transaction))
#pragma warning restore CA2100
        {
            hold.Parameters.AddWithValue(parameter.Name, parameter.Value);
            await hold.ExecuteNonQueryAsync();
        }

        int pid;
        await using (var self = new NpgsqlCommand("SELECT pg_backend_pid()", connection, transaction))
        {
            pid = (int)(await self.ExecuteScalarAsync())!;
        }

        var guesses = Enumerable.Range(0, count).Select(_ => Task.Run(guess)).ToArray();

        // Every request waiting behind this lock, directly or behind another that waits for it; those waiting for the row itself
        // (its transaction or its tuple) have compared their code.
        const string Waiting =
            """
            WITH RECURSIVE blocked(pid) AS (
                SELECT a.pid FROM pg_stat_activity a WHERE @me = ANY(pg_blocking_pids(a.pid))
                UNION
                SELECT a.pid FROM pg_stat_activity a JOIN blocked b ON b.pid = ANY(pg_blocking_pids(a.pid)))
            SELECT count(*)::int AS waiting,
                   count(*) FILTER (WHERE a.wait_event IN ('transactionid', 'tuple'))::int AS at_row
            FROM blocked JOIN pg_stat_activity a USING (pid)
            """;
        var (waiting, atRow) = (0, 0);
        await using var probe = new NpgsqlConnection(database.AdminConnectionString);
        await probe.OpenAsync();
        for (var tries = 0; tries < 200; tries++)
        {
            await using var command = new NpgsqlCommand(Waiting, probe);
            command.Parameters.AddWithValue("me", pid);
            await using var reader = await command.ExecuteReaderAsync();
            await reader.ReadAsync();
            (waiting, atRow) = (reader.GetInt32(0), reader.GetInt32(1));
            if (waiting >= count)
            {
                break;
            }

            await Task.Delay(50);
        }

        await transaction.RollbackAsync();
        var answers = await Task.WhenAll(guesses);
        waiting.ShouldBe(count, "every guess waits behind the held row");
        return (atRow, answers);
    }
}
