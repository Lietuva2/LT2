using System.Runtime.CompilerServices;
using FluentValidation;
using Lt2.Api.Contracts;
using Lt2.SharedKernel;
using Lt2.Web.Endpoints;
using Microsoft.AspNetCore.Authorization;

namespace Lt2.Web.Services;

/// <summary>
/// The writes of the server's API clients (design 3.1). On the server the clients run the reads in-process, for the pages it
/// renders and the islands it prerenders; a write from an island is sent by the browser over HTTP, where its endpoint applies
/// the policy, the rate limit and the validator. A write that no server-rendered form sends therefore refuses to run on the
/// server (<see cref="BrowserOnly{TApi}"/>), so it can never write without the endpoint's checks; the few that a form sends
/// (the sign-in form, the feedback form, "Atsijungti", the MP mail pages, the members' stop page) apply the same checks here
/// (<see cref="RefusalAsync{T}"/>) and share the endpoint's handler. <c>ServerWriteTests</c> (architecture) holds the list.
/// </summary>
internal static class ServerWrites
{
    /// <summary>The refusal of a write the server's client does not run; thrown, because reaching it is a fault in the code.</summary>
    public static NotSupportedException BrowserOnly<TApi>([CallerMemberName] string method = "") =>
        new(Refusal(typeof(TApi), method));

    /// <summary>The refusal's message, naming the interface and the method.</summary>
    public static string Refusal(Type api, string method)
    {
        ArgumentNullException.ThrowIfNull(api);
        return $"{api.Name}.{method} is a write the browser sends over HTTP; the server's client does not run it (design 3.1).";
    }

    /// <summary>
    /// What the endpoint's filters would refuse for a server-rendered form's write, in the endpoint's order: its authorisation
    /// policy when it names one, then the shared validator for <typeparamref name="T"/> (<see cref="ValidationFilter{T}"/>).
    /// Null when the write may go on. The terms of use (<see cref="Security.TermsGate"/>) are the form's own question: every
    /// such write but the feedback form is on <see cref="Lt2.Api.Contracts.Me.TermsExemptions.Routes"/>.
    /// </summary>
    public static async Task<ApiProblem?> RefusalAsync<T>(HttpContext? http, string? policy, T? request, ErrorMapper errors, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (http is null)
        {
            return errors.ToProblem(Error.Unauthorized("auth.required"));
        }

        if (policy is not null && !(await http.RequestServices.GetRequiredService<IAuthorizationService>().AuthorizeAsync(http.User, http, policy)).Succeeded)
        {
            return errors.ToProblem(http.User.Identity?.IsAuthenticated == true ? Error.Forbidden("forbidden") : Error.Unauthorized("auth.required"));
        }

        var invalid = await ValidationFilter<T>.ErrorsAsync(http.RequestServices.GetRequiredService<IValidator<T>>(), request, ct);
        return invalid is null ? null : errors.ValidationProblem(invalid);
    }
}
