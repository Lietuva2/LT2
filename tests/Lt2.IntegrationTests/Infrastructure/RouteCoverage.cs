using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// AGENTS.md: every API operation has an integration test over HTTP. Every factory (<see cref="Lt2Factory"/>) notes the
/// <c>/api/v1</c> routes its host maps and the ones a request reached, with whether one was answered below 400; at the end of
/// the run <see cref="WriteReport"/> lists, in <c>output/route-coverage.txt</c> beside the test assembly, the routes no test
/// reached and those only ever refused. A report, not a test: it means something only after the whole project ran (a filtered
/// run lists what it left out), and a refusal can be what a test is about.
/// </summary>
public static class RouteCoverage
{
    private const string ApiPrefix = "/api/v1";

    private static readonly ConcurrentDictionary<string, byte> Mapped = new(StringComparer.Ordinal);

    /// <summary>Each reached route ("METHOD pattern"), and whether any answer to it was below 400.</summary>
    private static readonly ConcurrentDictionary<string, bool> Reached = new(StringComparer.Ordinal);

    public static string ReportPath => Path.Combine(AppContext.BaseDirectory, "output", "route-coverage.txt");

    /// <summary>Notes the API routes a host maps.</summary>
    public static void NoteMapped(EndpointDataSource endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        foreach (var key in endpoints.Endpoints.OfType<RouteEndpoint>().SelectMany(Keys))
        {
            Mapped.TryAdd(key, 0);
        }
    }

    /// <summary>Notes the API route a finished request reached, if any.</summary>
    public static void NoteReached(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.GetEndpoint() is not RouteEndpoint endpoint)
        {
            return;
        }

        var answered = context.Response.StatusCode < 400;
        var method = context.Request.Method + " ";
        foreach (var key in Keys(endpoint).Where(k => k.StartsWith(method, StringComparison.Ordinal) || k.StartsWith("* ", StringComparison.Ordinal)))
        {
            Reached.AddOrUpdate(key, answered, (_, before) => before || answered);
        }
    }

    /// <summary>Writes the report; called once, when the run's database fixture is disposed.</summary>
    public static void WriteReport()
    {
        if (Mapped.IsEmpty)
        {
            return;
        }

        var never = Mapped.Keys.Where(k => !Reached.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();
        var refused = Mapped.Keys.Where(k => Reached.TryGetValue(k, out var answered) && !answered).Order(StringComparer.Ordinal).ToList();
        var text = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"API routes: {Mapped.Count}; reached by a request: {Mapped.Count - never.Count}.")
            .AppendLine("Meaningful only after the whole project ran.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Reached by no request ({never.Count}):");
        never.ForEach(k => text.Append("  ").AppendLine(k));
        text.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"Reached, but every answer was 400 or above ({refused.Count}):");
        refused.ForEach(k => text.Append("  ").AppendLine(k));

        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
        File.WriteAllText(ReportPath, text.ToString());
    }

    private static IEnumerable<string> Keys(RouteEndpoint endpoint)
    {
        var pattern = "/" + (endpoint.RoutePattern.RawText ?? "").TrimStart('/');
        if (!pattern.StartsWith(ApiPrefix + "/", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
        return methods is { Count: > 0 } ? methods.Select(m => m + " " + pattern) : ["* " + pattern];
    }
}
