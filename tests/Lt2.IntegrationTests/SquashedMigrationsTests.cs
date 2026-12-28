using Lt2.IntegrationTests.Infrastructure;
using Lt2.Migrator;
using Lt2.Notifications.Infrastructure;
using Lt2.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// A database made by the migrations that <see cref="SquashedMigrations"/> replaced goes on without losing anything; one that
/// stopped earlier is refused and left as it was. Each test uses a database of its own.
/// </summary>
public sealed class SquashedMigrationsTests(DatabaseFixture database)
{
    [Fact]
    public async Task A_database_with_all_the_old_migrations_keeps_its_rows_and_takes_the_new_history() =>
        await WithOwnDatabaseAsync("lt2_squashed_all", async (configuration, connection) =>
        {
            foreach (var (schema, lastOld, _) in SquashedMigrations.Modules)
            {
                await RewriteHistoryAsync(connection, schema, "20261112000000_Initial", lastOld);
            }

            await MigrationRunner.RunAsync(configuration, [], TestContext.Current.CancellationToken);

            foreach (var (schema, _, initial) in SquashedMigrations.Modules)
            {
                (await HistoryAsync(connection, schema)).ShouldBe(schema == "notify" ? NotifyMigrations() : [initial], schema);
            }

            (await ScalarAsync(connection, "SELECT count(*) FROM identity.invitation")).ShouldBe(1L);
        });

    [Fact]
    public async Task A_database_that_stopped_at_an_older_migration_is_refused_and_left_as_it_was() =>
        await WithOwnDatabaseAsync("lt2_squashed_older", async (configuration, connection) =>
        {
            foreach (var (schema, lastOld, _) in SquashedMigrations.Modules)
            {
                await RewriteHistoryAsync(connection, schema, schema == "appeals" ? "20261222142713_BroadInterest" : lastOld);
            }

            var refused = await Should.ThrowAsync<InvalidOperationException>(
                () => MigrationRunner.RunAsync(configuration, [], TestContext.Current.CancellationToken));

            refused.Message.ShouldContain("20261222142713_BroadInterest");
            foreach (var (schema, lastOld, _) in SquashedMigrations.Modules)
            {
                (await HistoryAsync(connection, schema)).ShouldBe([schema == "appeals" ? "20261222142713_BroadInterest" : lastOld], schema);
            }
        });

    private async Task WithOwnDatabaseAsync(string name, Func<IConfiguration, NpgsqlConnection, Task> test)
    {
        await database.ExecuteAsync($"CREATE DATABASE {name}");
        try
        {
            string InOwn(string connectionString) =>
                new NpgsqlConnectionStringBuilder(connectionString) { Database = name, Pooling = false }.ConnectionString;
            var shared = database.MigratorConfiguration();
            var configuration = new ConfigurationBuilder()
                .AddConfiguration(shared)
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Admin"] = InOwn(shared.GetConnectionString("Admin")!),
                    ["ConnectionStrings:Lt2"] = InOwn(shared.GetConnectionString("Lt2")!),
                })
                .Build();
            await MigrationRunner.RunAsync(configuration, ["--seed-invitation", "SENA-2026:5"], TestContext.Current.CancellationToken);
            await using (var notify = Notify(InOwn(database.MigratorConnectionString)))
            {
                // The tables as the old migrations left them: without what came after Initial.
                await notify.GetService<IMigrator>().MigrateAsync(NotifyMigrations()[0], TestContext.Current.CancellationToken);
            }

            await using var connection = new NpgsqlConnection(InOwn(database.AdminConnectionString));
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await test(configuration, connection);
        }
        finally
        {
            await database.ExecuteAsync($"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static NotificationsDb Notify(string connectionString)
    {
        var options = new DbContextOptionsBuilder<NotificationsDb>();
        options.UseLt2Npgsql(connectionString, "notify");
        return new NotificationsDb(options.Options);
    }

    /// <summary>The one module with migrations after its <c>Initial</c>: a module that gets one is taken back to its Initial above too.</summary>
    private static List<string> NotifyMigrations()
    {
        using var notify = Notify("Host=localhost");
        return [.. notify.Database.GetMigrations()];
    }

    private static async Task RewriteHistoryAsync(NpgsqlConnection connection, string schema, params string[] applied)
    {
        await using var command = new NpgsqlCommand(
            $"DELETE FROM {schema}.__ef_migrations_history; INSERT INTO {schema}.__ef_migrations_history SELECT unnest(@applied), '10.0.16'", connection);
        command.Parameters.AddWithValue("applied", applied);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<List<string>> HistoryAsync(NpgsqlConnection connection, string schema)
    {
        await using var command = new NpgsqlCommand($"SELECT migration_id FROM {schema}.__ef_migrations_history ORDER BY 1", connection);
        await using var rows = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var applied = new List<string>();
        while (await rows.ReadAsync(TestContext.Current.CancellationToken))
        {
            applied.Add(rows.GetString(0));
        }

        return applied;
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }
}
