using System.Reflection;
using Hangfire.Server;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Lt2.Jobs;

/// <summary>The worker's Hangfire queues (design 9.1): the Seimas import has its own, so it never holds a worker the other jobs need.</summary>
public static class JobQueues
{
    /// <summary>Every job but the import's.</summary>
    public const string Default = "default";

    /// <summary>The Seimas import, scheduled and by hand (design 7.2).</summary>
    public const string Import = "import";
}

/// <summary>
/// One run of the job at a time, and a run that finds an earlier one still running is skipped at once rather than waiting
/// for it while holding a worker: the job's next run does the work. The worker's <see cref="SingleRunFilter"/> acts on it.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SingleRunAttribute : Attribute
{
    /// <summary>The job parameter that says why a run did nothing; the import's scheduled job uses it too.</summary>
    public const string SkippedParameter = "Skipped";
}

/// <summary>
/// The worker's Hangfire server filter for <see cref="SingleRunAttribute"/>: before the job runs it takes a PostgreSQL session
/// advisory lock named after the job's method, on a connection of its own held until the run ends (so a stopped worker lets
/// go of it with its connection, and no run is cut off by a lock's timeout). When an earlier run holds it, the run is
/// cancelled (Hangfire records it as succeeded), with a log line at information level and the job parameter
/// <see cref="SingleRunAttribute.SkippedParameter"/>, so "Trigger now" is never silent (design 6.3).
/// </summary>
public sealed class SingleRunFilter(NpgsqlDataSource dataSource, ILogger<SingleRunFilter> logger) : IServerFilter
{
    private const string Held = "lt2.single-run";

    public void OnPerforming(PerformingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var method = context.BackgroundJob.Job.Method;
        if (method.GetCustomAttribute<SingleRunAttribute>() is null)
        {
            return;
        }

        var name = LockName(method);
        var connection = dataSource.OpenConnection();
        try
        {
            using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(hashtextextended(@name, 0))", connection);
            command.Parameters.AddWithValue("name", name);
            if (command.ExecuteScalar() is true)
            {
                context.Items[Held] = connection;
                return;
            }
        }
        catch
        {
            connection.Dispose();
            throw;
        }

        connection.Dispose();
        logger.LogInformation("Job {Job} skipped: an earlier run is still running", name);
        context.SetJobParameter(SingleRunAttribute.SkippedParameter, "An earlier run of this job was still running, so this one did nothing; the next run does the work.");
        context.Canceled = true;
    }

    public void OnPerformed(PerformedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Items.Remove(Held, out var held) || held is not NpgsqlConnection connection)
        {
            return;
        }

        using (connection)
        {
            try
            {
                using var command = new NpgsqlCommand("SELECT pg_advisory_unlock(hashtextextended(@name, 0))", connection);
                command.Parameters.AddWithValue("name", LockName(context.BackgroundJob.Job.Method));
                command.ExecuteNonQuery();
            }
            catch
            {
                // A pooled session keeps its advisory locks: one whose unlock failed must not go back to the pool.
                NpgsqlConnection.ClearPool(connection);
                throw;
            }
        }
    }

    /// <summary>The lock's name: the job's type and method, so every run of one job, scheduled or by hand, shares it.</summary>
    internal static string LockName(MethodInfo method) => "lt2.jobs:" + method.DeclaringType?.FullName + "." + method.Name;
}
