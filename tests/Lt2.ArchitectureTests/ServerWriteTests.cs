using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Lt2.ArchitectureTests;

/// <summary>
/// Design 3.1: on the server the API clients only read; a write is sent by the browser over HTTP, where its endpoint applies
/// the policy, the rate limit and the validator. A server client's write therefore refuses to run (the interface's default, <c>BrowserOnly</c>),
/// except the few a server-rendered form sends, listed here with their forms, which apply the endpoint's checks themselves.
/// A write is what the browser's client sends as anything but GET: each method of each client interface is called on the
/// browser's implementation over a recording handler, and its server implementation is called with the same arguments on an
/// instance with nothing in it, so a body that reaches a module fails with something other than the refusal.
/// </summary>
public sealed class ServerWriteTests
{
    private static readonly Assembly Contracts = typeof(Lt2.Api.Contracts.ApiResult).Assembly;
    private static readonly Assembly Client = Assembly.Load("Lt2.Web.Client");
    private static readonly Assembly Web = Assembly.Load("Lt2.Web");

    /// <summary>The writes a server-rendered form sends (interface.method), each with its form.</summary>
    private static readonly Dictionary<string, string> FormWrites = new()
    {
        ["IAuthApi.RequestCodeAsync"] = "Pages/SignIn.razor",
        ["IAuthApi.SignOutAsync"] = "Layout/SignOutForm.razor",
        ["IFeedbackApi.SendAsync"] = "Feedback/FeedbackForm.razor",
        ["IMpMailApi.SetFrequencyAsync"] = "Digests/MpMailPage.razor",
        ["IMpMailApi.AskExtraAsync"] = "Digests/MpMailPage.razor",
        ["IMpMailApi.RemoveExtraAsync"] = "Digests/MpMailPage.razor",
        ["IMpMailApi.RenewAsync"] = "Digests/MpMailPage.razor",
        ["IMpMailApi.ConfirmExtraAsync"] = "Digests/MpMailConfirmPage.razor",
        ["IMpMailApi.StopCopiesAsync"] = "Digests/MpMailCopiesPage.razor",
        ["INoticeStopApi.StopAsync"] = "Digests/NoticeStopPage.razor",
        ["IPledgeApi.PledgeAsync"] = "Pledges/PledgePage.razor",
        ["IPledgeApi.ConfirmAsync"] = "Pledges/PledgePage.razor",
        ["IPledgeApi.WithdrawAsync"] = "Pledges/PledgePage.razor",
        ["IPledgeApi.PayAsync"] = "Pledges/PledgePage.razor",
        ["IPledgeApi.SetSupporterAsync"] = "Pledges/PledgePage.razor",
    };

    [Fact]
    public void Every_client_interface_has_one_browser_and_one_server_implementation()
    {
        var interfaces = ClientInterfaces();
        interfaces.Count.ShouldBeGreaterThan(20, "the contracts' client interfaces are found");
        foreach (var api in interfaces)
        {
            Implementations(Web, api, "Server").Count.ShouldBe(1, $"{api.Name}: one Server… implementation in Lt2.Web");
            if (Implementations(Client, api, "Http").Count == 0)
            {
                // A server page's own interface (the agenda page's): it may only read.
                api.GetMethods().Select(m => m.Name).Where(m => !m.StartsWith("Get", StringComparison.Ordinal))
                    .ShouldBeEmpty($"{api.Name} has no browser implementation, so it only reads");
            }
            else
            {
                Implementations(Client, api, "Http").Count.ShouldBe(1, $"{api.Name}: one Http… implementation in Lt2.Web.Client");
            }
        }
    }

    [Fact]
    public async Task A_server_client_runs_a_write_only_when_a_server_rendered_form_sends_it()
    {
        var writes = new List<string>();
        var failures = new List<string>();
        foreach (var api in ClientInterfaces())
        {
            if (Implementations(Client, api, "Http").SingleOrDefault() is not { } http)
            {
                continue; // a server page's own reads (the test above)
            }

            var server = Implementations(Web, api, "Server").Single();
            foreach (var method in api.GetMethods())
            {
                var name = $"{api.Name}.{method.Name}";
                var arguments = method.GetParameters().Select(p => Dummy(p.ParameterType)).ToArray();
                var verb = await VerbAsync(http, method, arguments);
                if (verb is null)
                {
                    failures.Add($"{name}: the browser's client sent no request (a write it does not implement is refused by the interface)");
                    continue;
                }

                if (verb == HttpMethod.Get)
                {
                    continue;
                }

                writes.Add(name);
                var refusal = await RefusalAsync(server, method, arguments);
                var refused = refusal is NotSupportedException && refusal.Message.StartsWith(name + " ", StringComparison.Ordinal);
                if (FormWrites.ContainsKey(name) && refused)
                {
                    failures.Add($"{name}: a server-rendered form sends it, but the server's client refuses it");
                }
                else if (!FormWrites.ContainsKey(name) && !refused)
                {
                    failures.Add($"{name}: a {verb} the server's client runs ({refusal?.GetType().Name ?? "no exception"}); leave it to the interface (BrowserOnly.Write<{api.Name}>()) or list its form here");
                }
            }
        }

        failures.ShouldBeEmpty();
        writes.Count.ShouldBeGreaterThan(100, "the writes are found");
        FormWrites.Keys.Except(writes).ShouldBeEmpty("every listed form write is a write");
    }

    [Fact]
    public void Each_listed_form_write_is_sent_by_its_form()
    {
        var components = Path.Combine(Lt2.Tests.Repository.Root.FullName, "src", "Lt2.Web", "Components");
        foreach (var (write, form) in FormWrites)
        {
            File.ReadAllText(Path.Combine(components, form)).ShouldContain("." + write.Split('.')[1] + "(", customMessage: $"{form} sends {write}");
        }
    }

    private static List<Type> ClientInterfaces() =>
        Contracts.GetExportedTypes()
            .Where(t => t.IsInterface && t.Name.StartsWith('I') && t.Name.EndsWith("Api", StringComparison.Ordinal))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

    private static List<Type> Implementations(Assembly assembly, Type api, string prefix) =>
        assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && t.Name.StartsWith(prefix, StringComparison.Ordinal) && api.IsAssignableFrom(t)).ToList();

    /// <summary>The method the browser's client sends for the call, over a handler that records it and answers an empty 200.</summary>
    private static async Task<HttpMethod?> VerbAsync(Type http, MethodInfo method, object?[] arguments)
    {
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://lt2.test/") };
        var apiHttp = Activator.CreateInstance(Client.GetType("Lt2.Web.Client.Api.ApiHttp", throwOnError: true)!, client);
        var instance = Activator.CreateInstance(http, apiHttp)!;
        await CallAsync(instance, method, arguments);
        return handler.Method;
    }

    /// <summary>What the server's client throws for the call on an instance with nothing in it; null when it throws nothing.</summary>
    private static Task<Exception?> RefusalAsync(Type server, MethodInfo method, object?[] arguments) =>
        CallAsync(RuntimeHelpers.GetUninitializedObject(server), method, arguments);

    private static async Task<Exception?> CallAsync(object instance, MethodInfo method, object?[] arguments)
    {
        try
        {
            if (method.Invoke(instance, arguments) is Task task)
            {
                await task;
            }

            return null;
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            return e.InnerException;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    private static object? Dummy(Type type)
    {
        if (type == typeof(string))
        {
            return "XVP-0412";
        }

        if (type == typeof(Guid))
        {
            return Guid.NewGuid();
        }

        if (type == typeof(DateOnly))
        {
            return new DateOnly(2026, 11, 24);
        }

        if (type.IsValueType)
        {
            return Nullable.GetUnderlyingType(type) is { } inner ? Dummy(inner) : Activator.CreateInstance(type);
        }

        if (type.IsArray || (type.IsGenericType && type.GetGenericArguments().Length == 1 && type.IsAssignableFrom(type.GetGenericArguments()[0].MakeArrayType())))
        {
            return Array.CreateInstance(type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0], 0);
        }

        return type.GetConstructor(Type.EmptyTypes) is { } constructor ? constructor.Invoke(null) : RuntimeHelpers.GetUninitializedObject(type);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method ??= request.Method;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
        }
    }
}
