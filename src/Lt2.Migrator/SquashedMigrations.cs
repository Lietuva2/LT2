using Lt2.SharedKernel.Persistence;
using Npgsql;

namespace Lt2.Migrator;

/// <summary>
/// The modules' migrations up to 2026-12-28 are one <c>Initial</c> per module. A database that already has all the old ones
/// (the trial's, a developer's) has the tables that <c>Initial</c> makes, so its history is rewritten to say so and nothing is
/// created again. A database that stopped at an older one is refused. This class goes once no such database is left.
/// </summary>
public static class SquashedMigrations
{
    private const string LastCommitWithTheOldOnes = "9fda49d3";

    /// <summary>Each schema's last old migration and the one that replaced them all.</summary>
    public static IReadOnlyList<(string Schema, string LastOld, string Initial)> Modules { get; } =
    [
        ("identity", "20261224223704_LevelWorkedOut", "20261228185740_Initial"),
        ("notify", "20261228153646_PushDeviceRefused", "20261228185746_Initial"),
        ("parliament", "20261227012322_ProposalWithdrawnAt", "20261228185754_Initial"),
        ("appeals", "20261224095557_ConfirmedPersons", "20261228185734_Initial"),
    ];

    /// <summary>Returns the schemas whose history was rewritten: none on an empty database and on every later run.</summary>
    public static async Task<IReadOnlyList<string>> AdoptAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var adopted = new List<string>();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var (schema, lastOld, initial) in Modules)
        {
            var table = $"{schema}.{Lt2Npgsql.MigrationsHistoryTable}";
            var applied = await AppliedAsync(connection, table, cancellationToken);
            if (applied.Count == 0 || applied.Contains(initial))
            {
                continue;
            }

            if (!applied.Contains(lastOld))
            {
                throw new InvalidOperationException(
                    $"The {schema} schema stops at the migration {applied.Max(StringComparer.Ordinal)}, older than this version can continue from. Run the migrator of commit {LastCommitWithTheOldOnes} first, or start with an empty database.");
            }

            await using var rewrite = new NpgsqlCommand(
                $"""
                INSERT INTO {table} (migration_id, product_version) SELECT @initial, product_version FROM {table} WHERE migration_id = @last;
                DELETE FROM {table} WHERE migration_id <> @initial;
                """,
                connection,
                transaction);
            rewrite.Parameters.AddWithValue("initial", initial);
            rewrite.Parameters.AddWithValue("last", lastOld);
            await rewrite.ExecuteNonQueryAsync(cancellationToken);
            adopted.Add(schema);
        }

        await transaction.CommitAsync(cancellationToken);
        return adopted;
    }

    private static async Task<HashSet<string>> AppliedAsync(NpgsqlConnection connection, string table, CancellationToken cancellationToken)
    {
        await using (var exists = new NpgsqlCommand("SELECT to_regclass(@table) IS NOT NULL", connection))
        {
            exists.Parameters.AddWithValue("table", table);
            if (await exists.ExecuteScalarAsync(cancellationToken) is not true)
            {
                return [];
            }
        }

        var applied = new HashSet<string>(StringComparer.Ordinal);
        await using var read = new NpgsqlCommand($"SELECT migration_id FROM {table}", connection);
        await using var rows = await read.ExecuteReaderAsync(cancellationToken);
        while (await rows.ReadAsync(cancellationToken))
        {
            applied.Add(rows.GetString(0));
        }

        return applied;
    }
}
