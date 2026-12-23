using Lt2.Appeals.Infrastructure;
using Lt2.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.13.3: the number of checks asked in a Vilnius day survives the migration that began to count them by day. A
/// database of its own is taken to the migration before it, given a day's attempts, and taken on.
/// </summary>
public sealed class DescriptionCheckMigrationTests(DatabaseFixture database)
{
    private const string Before = "20261222142713_BroadInterest";
    private const string After = "20261222234037_DescriptionCheckAsksPerDay";

    [Fact]
    public async Task The_checks_asked_before_the_migration_stay_counted_on_their_Vilnius_day()
    {
        const string name = "lt2_check_migration";
        await database.ExecuteAsync($"CREATE DATABASE {name}");
        var own = new NpgsqlConnectionStringBuilder(database.AdminConnectionString) { Database = name, Pooling = false }.ConnectionString;
        try
        {
            await using var db = new AppealsDb(AppealsDb.Options(own));
            await db.Database.ExecuteSqlRawAsync("CREATE SCHEMA IF NOT EXISTS appeals", TestContext.Current.CancellationToken);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(Before, TestContext.Current.CancellationToken);

            // 22:30 UTC in December is half past midnight in Vilnius, the next day.
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO appeals.description_check_attempt (bill_number, tried_at, outcome, asked_provider) VALUES
                    ('XVP-9001', '2026-12-22 21:30:00+00', 'accurate', true),
                    ('XVP-9002', '2026-12-22 22:30:00+00', 'failed', true),
                    ('XVP-9003', '2026-12-22 22:40:00+00', 'unavailable', false)
                """,
                TestContext.Current.CancellationToken);
            await migrator.MigrateAsync(After, TestContext.Current.CancellationToken);

            var counted = await db.DescriptionCheckAttempts.AsNoTracking().OrderBy(a => a.BillNumber).Select(a => new { a.AskedOn, a.Asks }).ToListAsync(TestContext.Current.CancellationToken);
            counted.Select(a => (a.AskedOn, a.Asks)).ShouldBe([(new DateOnly(2026, 12, 22), 1), (new DateOnly(2026, 12, 23), 1), (null, 0)]);
        }
        finally
        {
            await database.ExecuteAsync($"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }
}
