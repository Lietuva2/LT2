using System.Data.Common;
using Lt2.Identity.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.Identity.Infrastructure;

/// <summary>
/// The request's one read of <see cref="SessionFacts"/> per account and session (scoped: one per request). Safe for callers
/// at the same time: they await one read. A read that failed or was cancelled is not kept, and a caller whose own token
/// was not cancelled reads again rather than taking another caller's cancellation. <see cref="Forget"/> drops everything.
/// </summary>
internal sealed class SessionStateMemo
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(Guid UserId, Guid? SessionId), Lazy<Task<SessionFacts?>>> _reads = [];

    public async Task<SessionFacts?> GetAsync(
        (Guid UserId, Guid? SessionId) key, Func<CancellationToken, Task<SessionFacts?>> read, CancellationToken cancellationToken)
    {
        while (true)
        {
            Lazy<Task<SessionFacts?>> entry;
            lock (_gate)
            {
                if (!_reads.TryGetValue(key, out entry!) || (entry.IsValueCreated && (entry.Value.IsFaulted || entry.Value.IsCanceled)))
                {
                    entry = new Lazy<Task<SessionFacts?>>(() => read(cancellationToken));
                    _reads[key] = entry;
                }
            }

            try
            {
                return await entry.Value.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Another caller's token cancelled the shared read; this caller reads again.
                lock (_gate)
                {
                    if (_reads.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
                    {
                        _reads.Remove(key);
                    }
                }
            }
        }
    }

    /// <summary>Called on every write to the Identity schema in the request, and after its transaction commits.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _reads.Clear();
        }
    }
}

/// <summary>
/// Forgets the request's <see cref="SessionStateMemo"/> when an Identity context writes: after any command that is not a
/// <c>SELECT</c> (a <c>SaveChanges</c>, an <c>ExecuteUpdate</c> or <c>ExecuteDelete</c>, raw SQL) and again when a transaction
/// commits, so a read that ran while the write was not yet committed is not kept either. Both the memo of the scope that made
/// the context and that of the current request are forgotten: the session store writes through a scope of its own (a
/// sign-in's new row, a sign-out's deleted one). Forgetting too often costs one more read; never forgetting would let a check
/// after a change in the same request see the state before it.
/// </summary>
internal sealed class SessionStateWrites(SessionStateMemo? scope, IHttpContextAccessor? request)
{
    /// <summary>The interceptors an Identity context made in <paramref name="services"/> (a scope) carries.</summary>
    public static IInterceptor[] For(IServiceProvider services)
    {
        var writes = new SessionStateWrites(services.GetService<SessionStateMemo>(), services.GetService<IHttpContextAccessor>());
        return [new Commands(writes), new Transactions(writes)];
    }

    /// <summary>Whether a command can change data: anything but a plain <c>SELECT</c>.</summary>
    internal static bool Writes(string commandText) =>
        !commandText.AsSpan().TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase);

    private void AfterCommand(DbCommand command)
    {
        if (Writes(command.CommandText))
        {
            Forget();
        }
    }

    private void Forget()
    {
        scope?.Forget();
        if (request?.HttpContext?.RequestServices.GetService<SessionStateMemo>() is { } current && !ReferenceEquals(current, scope))
        {
            current.Forget();
        }
    }

    private sealed class Commands(SessionStateWrites writes) : DbCommandInterceptor
    {
        public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
        {
            writes.AfterCommand(command);
            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            writes.AfterCommand(command);
            return ValueTask.FromResult(result);
        }

        public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
        {
            writes.AfterCommand(command);
            return result;
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            writes.AfterCommand(command);
            return ValueTask.FromResult(result);
        }

        public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
        {
            writes.AfterCommand(command);
            return result;
        }

        public override ValueTask<object?> ScalarExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
        {
            writes.AfterCommand(command);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class Transactions(SessionStateWrites writes) : DbTransactionInterceptor
    {
        public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => writes.Forget();

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            writes.Forget();
            return Task.CompletedTask;
        }
    }
}
