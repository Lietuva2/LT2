using Lt2.Identity.Application;
using Lt2.Identity.Infrastructure;

namespace Lt2.UnitTests;

/// <summary>
/// The request's one read of the staff and MP session state (design 9.5, 6.2): callers at the same time share it, a failed
/// or cancelled read is not kept, one caller's cancellation is not another's, and a write forgets it.
/// </summary>
public sealed class SessionStateMemoTests
{
    private static readonly (Guid, Guid?) Key = (Guid.NewGuid(), Guid.NewGuid());

    private static SessionFacts Facts() => new(Key.Item1, true, null, null, false, false, null, false, false, [], true, null, null);

    [Fact]
    public async Task Callers_at_the_same_time_share_one_read()
    {
        var memo = new SessionStateMemo();
        var reads = 0;
        var release = new TaskCompletionSource<SessionFacts?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<SessionFacts?> Read(CancellationToken _)
        {
            Interlocked.Increment(ref reads);
            return release.Task;
        }

        var callers = Enumerable.Range(0, 8).Select(_ => Task.Run(() => memo.GetAsync(Key, Read, CancellationToken.None))).ToList();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        release.SetResult(Facts());
        var answers = await Task.WhenAll(callers);

        reads.ShouldBe(1);
        answers.Distinct().Count().ShouldBe(1);
        (await memo.GetAsync(Key, Read, CancellationToken.None)).ShouldBeSameAs(answers[0]);
        reads.ShouldBe(1, "a later caller in the request takes the same read");
    }

    [Fact]
    public async Task Another_account_or_session_is_read_apart()
    {
        var memo = new SessionStateMemo();
        var reads = 0;
        Task<SessionFacts?> Read(CancellationToken _)
        {
            reads++;
            return Task.FromResult<SessionFacts?>(Facts());
        }

        await memo.GetAsync(Key, Read, CancellationToken.None);
        await memo.GetAsync((Key.Item1, Guid.NewGuid()), Read, CancellationToken.None);
        await memo.GetAsync((Guid.NewGuid(), Key.Item2), Read, CancellationToken.None);
        reads.ShouldBe(3);
    }

    [Fact]
    public async Task Forgetting_makes_the_next_caller_read_again()
    {
        var memo = new SessionStateMemo();
        var reads = 0;
        Task<SessionFacts?> Read(CancellationToken _)
        {
            reads++;
            return Task.FromResult<SessionFacts?>(Facts());
        }

        await memo.GetAsync(Key, Read, CancellationToken.None);
        memo.Forget();
        await memo.GetAsync(Key, Read, CancellationToken.None);
        reads.ShouldBe(2);
    }

    [Fact]
    public async Task A_failed_read_is_not_kept()
    {
        var memo = new SessionStateMemo();
        var reads = 0;
        Task<SessionFacts?> Read(CancellationToken _) =>
            ++reads == 1 ? Task.FromException<SessionFacts?>(new InvalidOperationException("database")) : Task.FromResult<SessionFacts?>(Facts());

        await Should.ThrowAsync<InvalidOperationException>(() => memo.GetAsync(Key, Read, CancellationToken.None));
        (await memo.GetAsync(Key, Read, CancellationToken.None)).ShouldNotBeNull();
        reads.ShouldBe(2);
    }

    [Fact]
    public async Task One_callers_cancellation_does_not_cancel_another()
    {
        var memo = new SessionStateMemo();
        using var first = new CancellationTokenSource();
        var reads = 0;
        Task<SessionFacts?> Read(CancellationToken token)
        {
            reads++;
            return reads == 1 ? Task.Delay(Timeout.Infinite, token).ContinueWith<SessionFacts?>(_ => null, token) : Task.FromResult<SessionFacts?>(Facts());
        }

        var cancelled = memo.GetAsync(Key, Read, first.Token);
        var other = memo.GetAsync(Key, Read, CancellationToken.None);
        await first.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => cancelled);
        (await other).ShouldNotBeNull("the other caller reads again with its own token");
        reads.ShouldBe(2);
    }

    [Theory]
    [InlineData("SELECT s.id FROM identity.session AS s", false)]
    [InlineData("  select 1", false)]
    [InlineData("UPDATE identity.session SET passkey_confirmed_at = @p", true)]
    [InlineData("DELETE FROM identity.session WHERE id = @id", true)]
    [InlineData("INSERT INTO identity.session (id) VALUES (@p0) RETURNING xmin", true)]
    [InlineData("SAVEPOINT a", true)]
    [InlineData("SELECT pg_advisory_xact_lock(@key)", false)]
    public void A_command_that_is_not_a_select_counts_as_a_write(string sql, bool writes) =>
        SessionStateWrites.Writes(sql).ShouldBe(writes);
}
