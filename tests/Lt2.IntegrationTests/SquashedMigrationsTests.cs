using Lt2.Appeals.Infrastructure;
using Lt2.Identity.Infrastructure;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Migrator;
using Lt2.Notifications.Infrastructure;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Lt2.IntegrationTests;

/// <summary>
/// A database made by the migrations that <see cref="SquashedMigrations"/> replaced goes on without losing anything; any other
/// old one is refused and left as it was. Each test uses a database of its own.
/// </summary>
public sealed class SquashedMigrationsTests(DatabaseFixture database)
{
    [Fact]
    public async Task A_database_with_all_the_old_migrations_keeps_its_rows_and_takes_the_new_history() =>
        await WithOwnDatabaseAsync("lt2_squashed_all", async (configuration, connection) =>
        {
            foreach (var (schema, _, old) in SquashedMigrations.Modules)
            {
                await RewriteHistoryAsync(connection, schema, old);
            }

            foreach (var run in new[] { "the upgrade", "a second run" })
            {
                await MigrationRunner.RunAsync(configuration, [], TestContext.Current.CancellationToken);

                foreach (var (schema, initial, _) in SquashedMigrations.Modules)
                {
                    (await HistoryAsync(connection, schema)).ShouldBe(schema switch
                    {
                        "notify" => MigrationsOf(Notify),
                        "identity" => MigrationsOf(Identity),
                        "parliament" => MigrationsOf(Parliament),
                        "appeals" => MigrationsOf(Appeals),
                        _ => [initial],
                    }, $"{schema}, {run}");
                }

                (await ScalarAsync(connection, "SELECT count(*) FROM identity.invitation")).ShouldBe(1L, run);
            }
        });

    /// <summary>
    /// Design 8.13: a description the summary job made from the explanatory note before its address was kept is known to be; one with
    /// an address a person gave is not, since a conclusion's address has the same form.
    /// </summary>
    [Fact]
    public async Task The_upgrade_knows_the_explanatory_notes_the_summary_job_named_before() =>
        await WithOwnDatabaseAsync("lt2_squashed_notes", async (configuration, connection) =>
        {
            foreach (var (number, address, byPerson) in new[] { ("XVP-1", "TAK/rastas", false), ("XVP-2", "TAK/isvada", true), ("XVP-3", "TAP/projektas", false) })
            {
                await using var command = new NpgsqlCommand(
                    """
                    WITH record AS (
                        INSERT INTO appeals.bill_record (id, bill_number, description, description_url, status, opened_at, sending, threshold_set_by, changed_at)
                        VALUES (gen_random_uuid(), @number, 'Aprašymas.', @address, 'open', now(), 'auto', 'system', now()) RETURNING id)
                    INSERT INTO appeals.revision (id, entity_kind, entity_id, field, new_value, changed_by_user_id, changed_at)
                    SELECT gen_random_uuid(), 'record', id, 'description_url', @address, CASE WHEN @person THEN gen_random_uuid() END, now() FROM record
                    """, connection);
                command.Parameters.AddWithValue("number", number);
                command.Parameters.AddWithValue("address", "https://e-seimas.lrs.lt/portal/legalAct/lt/" + address);
                command.Parameters.AddWithValue("person", byPerson);
                await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            }

            await MigrationRunner.RunAsync(configuration, [], TestContext.Current.CancellationToken);

            (await ColumnAsync(connection, "SELECT concat_ws(' ', bill_number, explanatory_note_url) FROM appeals.bill_record ORDER BY 1"))
                .ShouldBe(["XVP-1 https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/rastas", "XVP-2", "XVP-3"]);
        });

    [Theory]
    [InlineData("20261227180441_OutboxUsefulUntil", null, "lacks 1 of the 30 migrations this version continues from, the first 20261227180441_OutboxUsefulUntil")]
    [InlineData(null, "20261228100000_NeverMerged", "does not know: 20261228100000_NeverMerged")]
    public async Task An_old_history_with_a_gap_or_an_unknown_migration_is_refused_though_it_has_the_last_one(string? without, string? with, string reason) =>
        await WithOwnDatabaseAsync(without is null ? "lt2_squashed_unknown" : "lt2_squashed_gap", async (configuration, connection) =>
        {
            foreach (var (schema, _, old) in SquashedMigrations.Modules)
            {
                await RewriteHistoryAsync(connection, schema, schema == "notify" ? [.. old.Where(id => id != without), .. with is null ? [] : new[] { with }] : old);
            }

            var before = await StateAsync(connection);

            var refused = await Should.ThrowAsync<InvalidOperationException>(
                () => MigrationRunner.RunAsync(configuration, [], TestContext.Current.CancellationToken));

            refused.Message.ShouldContain("notify");
            refused.Message.ShouldContain(reason);
            (await StateAsync(connection)).ShouldBe(before);
        });

    /// <summary>
    /// A partial restore: a module's tables without its history look like a new module's schema only until the first
    /// <c>CREATE TABLE</c>. <c>audit</c> has no old migrations to replace, and its history covers <c>config</c> too.
    /// </summary>
    [Theory]
    [InlineData("notify", "DELETE FROM notify.__ef_migrations_history")]
    [InlineData("notify", "DROP TABLE notify.__ef_migrations_history")]
    [InlineData("audit", "DROP TABLE audit.__ef_migrations_history, audit.event")]
    public async Task Tables_without_their_migration_history_are_refused_and_left_as_they_were(string schema, string loss) =>
        await WithOwnDatabaseAsync("lt2_squashed_lost", async (configuration, connection) =>
        {
            foreach (var (module, _, old) in SquashedMigrations.Modules)
            {
                await RewriteHistoryAsync(connection, module, old);
            }

            await ScalarAsync(connection, loss);
            var before = await StateAsync(connection);

            var refused = await Should.ThrowAsync<InvalidOperationException>(
                () => MigrationRunner.RunAsync(configuration, [], TestContext.Current.CancellationToken));

            refused.Message.ShouldContain($"its migration history ({schema}.__ef_migrations_history) is missing or empty. Nothing was changed.");
            (await StateAsync(connection)).ShouldBe(before);
        });

    /// <summary>
    /// The upgrade a deploy tries with new passwords, while the previous version still runs: refused before the first change, so
    /// that version still signs in to the database. In a PostgreSQL of its own, since roles belong to the whole server.
    /// </summary>
    [Fact]
    public async Task A_refused_upgrade_changes_no_password_owner_grant_or_schema()
    {
        await using var container = new PostgreSqlBuilder("postgres:19").WithDatabase("lt2").WithUsername("postgres").WithPassword("postgres-test-password").Build();
        await container.StartAsync(TestContext.Current.CancellationToken);
        await MigrationRunner.RunAsync(Configuration("old"), [], TestContext.Current.CancellationToken);
        await using var connection = new NpgsqlConnection(As("postgres", "postgres-test-password"));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        foreach (var (schema, _, old) in SquashedMigrations.Modules)
        {
            await RewriteHistoryAsync(connection, schema, schema == "appeals" ? old.TakeWhile(id => id != "20261222234037_DescriptionCheckAsksPerDay") : old);
        }

        // What the refused run would have put back or made: the owner, a grant, a schema.
        await ScalarAsync(connection, "ALTER DATABASE lt2 OWNER TO postgres; REVOKE CONNECT ON DATABASE lt2 FROM lt2_readonly; DROP SCHEMA usage CASCADE");
        var before = await StateAsync(connection);

        var refused = await Should.ThrowAsync<InvalidOperationException>(
            () => MigrationRunner.RunAsync(Configuration("new"), [], TestContext.Current.CancellationToken));

        refused.Message.ShouldContain("The appeals schema lacks 5 of the 45 migrations this version continues from, the first 20261222234037_DescriptionCheckAsksPerDay");
        (await StateAsync(connection)).ShouldBe(before);
        foreach (var role in new[] { DatabaseRoles.App, DatabaseRoles.Worker })
        {
            await using var running = new NpgsqlConnection(As(role, "old-" + role));
            await running.OpenAsync(TestContext.Current.CancellationToken);
        }

        string As(string role, string password) =>
            new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Username = role, Password = password, Pooling = false }.ConnectionString;

        IConfiguration Configuration(string passwords) => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Admin"] = As("postgres", "postgres-test-password"),
                ["ConnectionStrings:Lt2"] = As(DatabaseRoles.Migrator, $"{passwords}-{DatabaseRoles.Migrator}"),
                ["Database:Password"] = $"{passwords}-{DatabaseRoles.Migrator}",
                ["Database:AppPassword"] = $"{passwords}-{DatabaseRoles.App}",
                ["Database:WorkerPassword"] = $"{passwords}-{DatabaseRoles.Worker}",
                ["Database:ReadonlyPassword"] = $"{passwords}-{DatabaseRoles.Readonly}",
            })
            .Build();
    }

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
            // The tables as the old migrations left them: without what came after Initial.
            await BackToInitialAsync(Notify, InOwn(database.MigratorConnectionString));
            await BackToInitialAsync(Identity, InOwn(database.MigratorConnectionString));
            await BackToInitialAsync(Parliament, InOwn(database.MigratorConnectionString));
            await BackToInitialAsync(Appeals, InOwn(database.MigratorConnectionString));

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

    private static IdentityDb Identity(string connectionString)
    {
        var options = new DbContextOptionsBuilder<IdentityDb>();
        options.UseLt2Npgsql(connectionString, "identity");
        return new IdentityDb(options.Options);
    }

    private static ParliamentDb Parliament(string connectionString)
    {
        var options = new DbContextOptionsBuilder<ParliamentDb>();
        options.UseLt2Npgsql(connectionString, "parliament");
        return new ParliamentDb(options.Options);
    }

    private static AppealsDb Appeals(string connectionString)
    {
        var options = new DbContextOptionsBuilder<AppealsDb>();
        options.UseLt2Npgsql(connectionString, "appeals");
        return new AppealsDb(options.Options);
    }

    /// <summary>For the modules with migrations after their <c>Initial</c>: one that gets its first is taken back to its Initial above too.</summary>
    private static List<string> MigrationsOf(Func<string, DbContext> module)
    {
        using var db = module("Host=localhost");
        return [.. db.Database.GetMigrations()];
    }

    private static async Task BackToInitialAsync(Func<string, DbContext> module, string connectionString)
    {
        await using var db = module(connectionString);
        await db.GetService<IMigrator>().MigrateAsync(MigrationsOf(module)[0], TestContext.Current.CancellationToken);
    }

    /// <summary>What a refused run must leave alone: the histories, the roles with their passwords, the owner, the schemas and every grant.</summary>
    private static async Task<List<string>> StateAsync(NpgsqlConnection connection)
    {
        var state = new List<string>();
        foreach (var (schema, _, _) in SquashedMigrations.Modules)
        {
            state.AddRange(await ScalarAsync(connection, $"SELECT to_regclass('{schema}.__ef_migrations_history') IS NOT NULL") is true
                ? (await HistoryAsync(connection, schema)).Select(id => $"{schema} {id}")
                : [$"{schema} without a history"]);
        }

        state.AddRange(await ColumnAsync(connection, "SELECT concat_ws(' ', rolname, rolcanlogin, rolpassword) FROM pg_authid WHERE rolname LIKE 'lt2%' ORDER BY 1"));
        state.AddRange(await ColumnAsync(connection, "SELECT concat_ws(' ', datname, datdba::regrole, datacl) FROM pg_database WHERE datname = current_database()"));
        state.AddRange(await ColumnAsync(connection, "SELECT concat_ws(' ', nspname, nspowner::regrole, nspacl) FROM pg_namespace ORDER BY 1"));
        state.AddRange(await ColumnAsync(connection, "SELECT concat_ws(' ', oid::regclass, relacl) FROM pg_class WHERE relkind IN ('r', 'S') ORDER BY 1"));
        return state;
    }

    private static async Task RewriteHistoryAsync(NpgsqlConnection connection, string schema, IEnumerable<string> applied)
    {
        await using var command = new NpgsqlCommand(
            $"DELETE FROM {schema}.__ef_migrations_history; INSERT INTO {schema}.__ef_migrations_history SELECT unnest(@applied), '10.0.16'", connection);
        command.Parameters.AddWithValue("applied", applied.ToArray());
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static Task<List<string>> HistoryAsync(NpgsqlConnection connection, string schema) =>
        ColumnAsync(connection, $"SELECT migration_id FROM {schema}.__ef_migrations_history ORDER BY 1");

    private static async Task<List<string>> ColumnAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var rows = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var values = new List<string>();
        while (await rows.ReadAsync(TestContext.Current.CancellationToken))
        {
            values.Add(rows.GetString(0));
        }

        return values;
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }
}
