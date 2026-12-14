using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.2: what happens to one argument happens one at a time under its lock (the author's edit and withdrawal, "Man
/// svarbu", a comment under it, a moderator's action on it), so none of them crosses another. Each test holds the argument's
/// lock in a transaction of its own, as an author's edit in progress would, and sees the request wait for it.
/// Each test frees its bill.
/// </summary>
public sealed class ReasonLockTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Bill = AppealSteps.ThirdBill;

    [Fact]
    public async Task A_moderators_publish_hide_and_merge_wait_for_the_arguments_lock_a_merge_for_both_arguments()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (author, _) = await Factory.MemberAsync("Autorė Laukianti");
        using var _a = author;
        try
        {
            await Database.PrepareBillAsync(author, moderator, Bill, "against");
            var first = (await author.RecordAsync(Bill)).Reasons.ShouldHaveSingleItem().Id;
            var second = await WriteAsync(author, "Antrasis argumentas, kurį moderatorius sujungs su pirmuoju.");
            var third = await WriteAsync(author, "Trečiasis argumentas, kurį moderatorius paslėps.");

            await WaitsForAsync(first, () => moderator.PostAsync(AppealRoutes.With(AppealRoutes.PublishReason, first), new ModerationRequest()), HttpStatusCode.NoContent);
            await WaitsForAsync(third, () => moderator.PostAsync(AppealRoutes.With(AppealRoutes.HideReason, third), new StatementRequest { Statement = "Bandymas." }), HttpStatusCode.NoContent);

            // A merge waits for the argument it merges into as well as for its own.
            await WaitsForAsync(
                first,
                () => moderator.PostAsync(AppealRoutes.With(AppealRoutes.MergeReason, second), new MergeReasonRequest { IntoReasonId = first, Statement = "Bandymas." }),
                HttpStatusCode.NoContent);
            (await author.AllReasonsAsync(Bill)).Select(r => r.Id).ShouldBe([first]);
        }
        finally
        {
            await Database.FreeBillAsync(Bill);
        }
    }

    [Fact]
    public async Task An_authors_withdrawal_waits_for_the_arguments_lock()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (author, _) = await Factory.MemberAsync("Autorė Atsiimanti");
        using var _a = author;
        try
        {
            await Database.PrepareBillAsync(author, moderator, Bill, "against");
            var reasonId = (await author.RecordAsync(Bill)).Reasons.ShouldHaveSingleItem().Id;
            await WaitsForAsync(reasonId, () => author.SendAsync(HttpMethod.Delete, AppealRoutes.ReasonOf(reasonId)), HttpStatusCode.NoContent);
            (await author.AllReasonsAsync(Bill)).ShouldBeEmpty();
        }
        finally
        {
            await Database.FreeBillAsync(Bill);
        }
    }

    /// <summary>
    /// A comment reads its argument after the lock: one hidden while the comment waited is not commented on, and no comment
    /// row is left under it.
    /// </summary>
    [Fact]
    public async Task A_comment_reads_its_argument_after_the_lock_and_is_refused_when_the_argument_went_meanwhile()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (author, _) = await Factory.MemberAsync("Autorė Argumento");
        using var _a = author;
        var (member, _) = await Factory.MemberAsync("Ona Komentatorė");
        using var _m = member;
        try
        {
            await Database.PrepareBillAsync(author, moderator, Bill, "against");
            var reasonId = (await author.RecordAsync(Bill)).Reasons.ShouldHaveSingleItem().Id;

            await using var connection = new Npgsql.NpgsqlConnection(Database.AdminConnectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await RunAsync(connection, transaction, "SELECT pg_advisory_xact_lock(hashtextextended(@k, 0))", reasonId);
            var comment = member.CommentAsync("reason", reasonId, "Komentaras, rašomas kol argumentas slepiamas.");
            await ShouldWaitAsync(reasonId);
            await RunAsync(connection, transaction, "UPDATE appeals.reason SET status = 'hidden' WHERE id = @r", reasonId);
            await transaction.CommitAsync();

            using var answer = await comment;
            await answer.ShouldBeProblemAsync(HttpStatusCode.NotFound, "comment.target-not-found");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.comment WHERE target_id = @r", ("r", reasonId))).ShouldBe(0);
        }
        finally
        {
            await Database.FreeBillAsync(Bill);
        }
    }

    private static async Task<Guid> WriteAsync(TestBrowser author, string text)
    {
        using var written = await author.WriteReasonAsync(Bill, "against", text);
        written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
        return (await written.ReadAsync<ReasonCreatedResponse>()).Id;
    }

    /// <summary>Holds the argument's lock, starts the request, sees it wait for that lock, lets go and expects the answer.</summary>
    private async Task WaitsForAsync(Guid reasonId, Func<Task<HttpResponseMessage>> send, HttpStatusCode expected)
    {
        await using var connection = new Npgsql.NpgsqlConnection(Database.AdminConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await RunAsync(connection, transaction, "SELECT pg_advisory_xact_lock(hashtextextended(@k, 0))", reasonId);
        var request = send();
        await ShouldWaitAsync(reasonId);
        await transaction.CommitAsync();
        using var answer = await request;
        answer.StatusCode.ShouldBe(expected, await answer.Content.ReadAsStringAsync());
    }

    /// <summary>A request waits for this argument's lock, not for any lock in the cluster.</summary>
    private async Task ShouldWaitAsync(Guid reasonId)
    {
        Task<long> WaitingAsync() => Database.ScalarAsync<long>(
            "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND ((classid::bigint << 32) | objid::bigint) = hashtextextended(@k, 0)",
            ("k", Key(reasonId)));
        for (var waited = 0; waited < 100 && await WaitingAsync() == 0; waited++)
        {
            await Task.Delay(100);
        }

        (await WaitingAsync()).ShouldBeGreaterThan(0, "the request waits for the argument's lock");
    }

    private static string Key(Guid reasonId) => "lt2.reason:" + reasonId.ToString("N");

    private static async Task RunAsync(Npgsql.NpgsqlConnection connection, Npgsql.NpgsqlTransaction transaction, string sql, Guid reasonId)
    {
#pragma warning disable CA2100 // Fixed SQL of the test.
        await using var command = new Npgsql.NpgsqlCommand(sql, connection, transaction);
#pragma warning restore CA2100
        command.Parameters.AddWithValue("k", Key(reasonId));
        command.Parameters.AddWithValue("r", reasonId);
        await command.ExecuteNonQueryAsync();
    }
}
