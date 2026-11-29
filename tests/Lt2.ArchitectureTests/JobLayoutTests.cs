using System.Reflection;
using Hangfire;
using Lt2.Jobs;

namespace Lt2.ArchitectureTests;

/// <summary>
/// Design 9.1: no job waits for another run of itself while holding a worker (Hangfire's DisableConcurrentExecution), and
/// every job of the Seimas import runs on the import's own queue, so it never holds a worker the other jobs need.
/// </summary>
public sealed class JobLayoutTests
{
    private static readonly MethodInfo[] JobMethods = typeof(IdentityPurgeJob).Assembly.GetExportedTypes()
        .Where(t => t.IsClass && t.Name.EndsWith("Job", StringComparison.Ordinal))
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Where(m => typeof(Task).IsAssignableFrom(m.ReturnType))
        .ToArray();

    [Fact]
    public void No_job_waits_for_an_earlier_run_while_holding_a_worker()
    {
        JobMethods.Length.ShouldBeGreaterThan(5);
        JobMethods.Where(m => m.GetCustomAttribute<DisableConcurrentExecutionAttribute>() is not null || m.DeclaringType!.GetCustomAttribute<DisableConcurrentExecutionAttribute>() is not null)
            .Select(m => m.DeclaringType!.Name + "." + m.Name)
            .ShouldBeEmpty();
    }

    [Fact]
    public void The_import_jobs_and_only_they_run_on_the_import_queue()
    {
        var import = new[] { typeof(ParliamentImportJob), typeof(ParliamentImportPartsJob) };
        foreach (var method in JobMethods)
        {
            var queue = method.GetCustomAttribute<QueueAttribute>()?.Queue ?? JobQueues.Default;
            queue.ShouldBe(import.Contains(method.DeclaringType) ? JobQueues.Import : JobQueues.Default, method.DeclaringType!.Name + "." + method.Name);
        }
    }
}
