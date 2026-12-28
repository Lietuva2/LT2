using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;

namespace Lt2.Jobs;

/// <summary>
/// Forgets a failed run after some days, for a job that runs often: Hangfire keeps failed runs for good, and an outage of the
/// Seimas's service would leave one every quarter of an hour. Hangfire lets only a job in a final state expire, so the failed
/// state is wrapped in one that says it is final; the dashboard, which goes by the state's name, lists it with the failed ones.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class FailedJobExpiresAttribute : JobFilterAttribute, IElectStateFilter, IApplyStateFilter
{
    public FailedJobExpiresAttribute(int days)
    {
        Days = days;

        // After Hangfire's own retry filter, which looks for its own failed state.
        Order = 100;
    }

    public int Days { get; }

    public void OnStateElection(ElectStateContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.CandidateState is FailedState failed)
        {
            context.CandidateState = new FinalFailedState(failed);
        }
    }

    public void OnStateApplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.NewState is FinalFailedState)
        {
            context.JobExpirationTimeout = TimeSpan.FromDays(Days);
        }
    }

    public void OnStateUnapplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
    {
        // A failed run triggered again: Hangfire sets its time to live by the state it goes to.
    }

    private sealed class FinalFailedState(FailedState failed) : IState
    {
        public string Name => failed.Name;

        public string? Reason => failed.Reason;

        public bool IsFinal => true;

        public bool IgnoreJobLoadException => failed.IgnoreJobLoadException;

        public Dictionary<string, string> SerializeData() => failed.SerializeData();
    }
}
