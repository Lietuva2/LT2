using System.Collections.Concurrent;
using System.Diagnostics;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// Counts the database commands run while answering one request: each request carries its own trace id, and Npgsql
/// reports every command as an activity in the trace of the request that ran it, with its SQL.
/// </summary>
public sealed class CommandCounter : IDisposable
{
    private readonly ConcurrentDictionary<ActivityTraceId, ConcurrentQueue<string>> _commands = new();
    private readonly ActivityListener _listener;

    public CommandCounter()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Npgsql" or "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.Source.Name == "Npgsql")
                {
                    // Only commands: Npgsql also reports opening a physical connection, with no SQL, and whether a request
                    // opens one depends on the pool's state, so counting those made the counts vary between runs.
                    if ((activity.GetTagItem("db.query.text") ?? activity.GetTagItem("db.statement")) is string { Length: > 0 } text)
                    {
                        _commands.GetOrAdd(activity.TraceId, _ => new()).Enqueue(text);
                    }
                }
            },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    /// <summary>The response to a GET and how many commands answering it ran.</summary>
    public async Task<(HttpResponseMessage Response, int Commands)> GetAsync(HttpClient client, string path)
    {
        var (response, commands) = await GetWithCommandsAsync(client, path);
        return (response, commands.Count);
    }

    /// <summary>The response to a GET and the SQL of every command answering it ran.</summary>
    public async Task<(HttpResponseMessage Response, IReadOnlyList<string> Commands)> GetWithCommandsAsync(HttpClient client, string path)
    {
        ArgumentNullException.ThrowIfNull(client);
        var trace = ActivityTraceId.CreateRandom();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");
        var response = await client.SendAsync(request);
        await response.Content.LoadIntoBufferAsync();
        return (response, _commands.TryGetValue(trace, out var commands) ? commands.ToList() : []);
    }

    /// <summary>A POST, as <see cref="SendWithCommandsAsync"/>.</summary>
    public Task<(HttpResponseMessage Response, IReadOnlyList<string> Commands)> PostWithCommandsAsync(TestBrowser browser, string path, object body) =>
        SendWithCommandsAsync(browser, HttpMethod.Post, path, body);

    /// <summary>
    /// The response to a write <paramref name="browser"/> sends as the client does (antiforgery, proof of work) and the SQL of every
    /// command answering the write itself ran; the token's and the proof's own requests are not counted.
    /// </summary>
    public async Task<(HttpResponseMessage Response, IReadOnlyList<string> Commands)> SendWithCommandsAsync(
        TestBrowser browser, HttpMethod method, string path, object body)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var trace = ActivityTraceId.CreateRandom();
        var response = await browser.SendAsync(
            method,
            path,
            body,
            prepare: request => request.Headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01"));
        await response.Content.LoadIntoBufferAsync();
        return (response, _commands.TryGetValue(trace, out var commands) ? commands.ToList() : []);
    }

    /// <summary>
    /// What <paramref name="send"/> returns and the SQL of every command its requests through <paramref name="client"/> ran:
    /// each of them, the antiforgery token's GET included, carries one trace id.
    /// </summary>
    public async Task<(T Result, IReadOnlyList<string> Commands)> TracedAsync<T>(HttpClient client, Func<Task<T>> send)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(send);
        var trace = ActivityTraceId.CreateRandom();
        client.DefaultRequestHeaders.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");
        try
        {
            var result = await send();
            return (result, _commands.TryGetValue(trace, out var commands) ? commands.ToList() : []);
        }
        finally
        {
            client.DefaultRequestHeaders.Remove("traceparent");
        }
    }

    /// <summary>
    /// What <paramref name="run"/> returns and the SQL of every command it ran in this process (a job called directly, not
    /// through HTTP): it runs under an activity of its own trace id, which the commands' activities inherit.
    /// </summary>
    public async Task<(T Result, IReadOnlyList<string> Commands)> RunTracedAsync<T>(Func<Task<T>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var trace = ActivityTraceId.CreateRandom();
        var previous = Activity.Current;
        using var activity = new Activity("test.run").SetParentId(trace, ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        activity.Start();
        try
        {
            var result = await run();
            return (result, _commands.TryGetValue(trace, out var commands) ? commands.ToList() : []);
        }
        finally
        {
            activity.Stop();
            Activity.Current = previous;
        }
    }

    public void Dispose() => _listener.Dispose();
}
