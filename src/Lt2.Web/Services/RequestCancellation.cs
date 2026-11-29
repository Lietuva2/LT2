using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Diagnostics;

namespace Lt2.Web.Services;

/// <summary>
/// The server's in-process API clients (<c>Server*Api</c>, design 3.1) read with the request's cancellation: a page that
/// passes no token (the interfaces default it) reads with <see cref="HttpContext.RequestAborted"/> of a GET or HEAD request,
/// so a render whose visitor has gone stops at its next read instead of working on. Applied once, where the clients are
/// registered, so neither the pages nor the clients pass it by hand. A token a caller passed is kept. Any other request (a
/// form, a write) runs as it is asked: nothing it starts is cut off halfway because its browser went away.
/// <para>
/// A read stopped this way ends the render with <see cref="RequestEndedException"/>, not with a cancellation: Blazor's
/// <c>ComponentBase</c> ignores a cancelled lifecycle task and would go on to render the page without its data (a bill with no
/// counts, answered 200). <see cref="UseRequestEnd"/> turns the exception into the answer for a request that ended.
/// </para>
/// </summary>
internal static class RequestCancellation
{
    /// <summary>Registers <typeparamref name="TImplementation"/> as <typeparamref name="TApi"/>, behind the request's cancellation.</summary>
    public static IServiceCollection AddServerApi<TApi, TImplementation>(this IServiceCollection services)
        where TApi : class
        where TImplementation : class, TApi
    {
        services.AddScoped<TImplementation>();
        services.AddScoped(provider => RequestCancellationProxy<TApi>.Wrap(
            provider.GetRequiredService<TImplementation>(), provider.GetRequiredService<IHttpContextAccessor>()));
        return services;
    }

    /// <summary>Whether a read that was given no token runs with the request's: only while rendering for a GET or HEAD.</summary>
    public static bool Applies(HttpContext? context) =>
        context is not null && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method));

    /// <summary>
    /// A read run with the request's token, for a page that reads outside the clients (the front page's copy of the agenda):
    /// cancelled with the request, it ends the render (<see cref="RequestEndedException"/>).
    /// </summary>
    public static async Task<T> ReadAsync<T>(HttpContext? context, Func<CancellationToken, Task<T>> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var token = context?.RequestAborted ?? CancellationToken.None;
        try
        {
            return await read(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw new RequestEndedException();
        }
    }

    /// <summary>
    /// Around every page: a render that ended with its request (<see cref="RequestEndedException"/>) is answered 499, as
    /// ASP.NET Core answers a request its client gave up on, with no status page and no error logged.
    /// </summary>
    public static IApplicationBuilder UseRequestEnd(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (!IsPage(context))
        {
            await next(context);
            return;
        }

        try
        {
            await next(context);
        }
        catch (RequestEndedException) when (context.RequestAborted.IsCancellationRequested && !context.Response.HasStarted)
        {
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            if (context.Features.Get<IStatusCodePagesFeature>() is { } statusPages)
            {
                statusPages.Enabled = false;
            }
        }
    });

    /// <summary>A Blazor page's endpoint (an <c>@page</c> component), the one kind of request the server's clients render.</summary>
    public static bool IsPage(HttpContext context) => context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null;

    internal static async Task<T> GuardAsync<T>(Task<T> task, CancellationToken token)
    {
        try
        {
            return await task;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw new RequestEndedException();
        }
    }

    internal static async Task GuardAsync(Task task, CancellationToken token)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw new RequestEndedException();
        }
    }
}

/// <summary>A page's read stopped because its request ended (its client went away, or its time ran out).</summary>
#pragma warning disable CA1032 // Thrown only by RequestCancellation, with no message to give.
internal sealed class RequestEndedException() : Exception("The request ended before the page was rendered.");
#pragma warning restore CA1032

/// <summary>The proxy of <see cref="RequestCancellation"/>: every call goes to the client, with each default token replaced.</summary>
#pragma warning disable CA1852 // DispatchProxy derives the proxy type from this class at run time, so it cannot be sealed.
internal class RequestCancellationProxy<TApi> : DispatchProxy
#pragma warning restore CA1852
    where TApi : class
{
    private static readonly MethodInfo GuardOfResult = typeof(RequestCancellation).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
        .Single(m => m.Name == nameof(RequestCancellation.GuardAsync) && m.IsGenericMethodDefinition);

    /// <summary>For each method: the positions of its <see cref="CancellationToken"/> parameters and how its task is guarded.</summary>
    private static readonly ConcurrentDictionary<MethodInfo, Shape> Shapes = new();

    private TApi? _target;
    private IHttpContextAccessor? _accessor;

    public static TApi Wrap(TApi target, IHttpContextAccessor accessor)
    {
        var proxy = Create<TApi, RequestCancellationProxy<TApi>>();
        var self = (RequestCancellationProxy<TApi>)(object)proxy;
        self._target = target;
        self._accessor = accessor;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        var shape = Shapes.GetOrAdd(targetMethod, Shape.Of);
        var context = _accessor!.HttpContext;
        var replaced = false;
        if (args is not null && RequestCancellation.Applies(context))
        {
            foreach (var position in shape.Tokens)
            {
                if (args[position] is not CancellationToken { CanBeCanceled: true })
                {
                    args[position] = context!.RequestAborted;
                    replaced = true;
                }
            }
        }

        object? result;
        try
        {
            result = targetMethod.Invoke(_target, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }

        if (!replaced || result is null)
        {
            return result;
        }

        var token = context!.RequestAborted;
        return shape.Guard is { } guard
            ? guard.Invoke(null, [result, token])
            : result is Task task ? RequestCancellation.GuardAsync(task, token) : result;
    }

    private sealed record Shape(int[] Tokens, MethodInfo? Guard)
    {
        public static Shape Of(MethodInfo method) => new(
            [.. method.GetParameters().Where(p => p.ParameterType == typeof(CancellationToken)).Select(p => p.Position)],
            method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)
                ? GuardOfResult.MakeGenericMethod(method.ReturnType.GetGenericArguments()[0])
                : null);
    }
}
