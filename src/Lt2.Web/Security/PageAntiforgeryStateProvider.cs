using Lt2.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lt2.Web.Security;

/// <summary>
/// The request-forgery token a server-rendered page carries (design 6.8, 9.5), in place of Blazor's own provider. Blazor
/// (ASP.NET Core 10) puts the token into every page it renders, in the WebAssembly components' persisted state at the end of
/// the page, island or not, and with it sets the token's cookie and <c>no-store</c>; that made each visitor's page differ.
/// This provider makes the token as Blazor's does (<see cref="IAntiforgery.GetAndStoreTokens"/>, or
/// <see cref="IAntiforgery.GetTokens"/> once the answer has started) for every page, except a visitor's public page that the
/// visitors' copy applies to (<see cref="VisitorCache.Applies"/>): that page starts no WebAssembly and posts no form, so it
/// carries no token, and a kept copy never hands one visitor's token to another.
/// <para>
/// Public API only: the persisted value is this class's <see cref="CurrentToken"/>, which Blazor stores under a key made from
/// the registered service type (<see cref="AntiforgeryStateProvider"/>) and the property's name, the same key the browser's
/// provider restores, so a member's islands get the token as before. A null token is not persisted at all.
/// </para>
/// </summary>
internal sealed class PageAntiforgeryStateProvider(IAntiforgery antiforgery, IHttpContextAccessor accessor) : AntiforgeryStateProvider
{
    private AntiforgeryRequestToken? _token;

    /// <summary>Replaces Blazor's provider; called after <c>AddRazorComponents</c>.</summary>
    public static void Register(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Scoped<AntiforgeryStateProvider, PageAntiforgeryStateProvider>());

    /// <summary>The token persisted into the page for the browser's islands (Blazor's persistent-service property).</summary>
    [PersistentState]
    public AntiforgeryRequestToken? CurrentToken
    {
        get => _token ??= GetAntiforgeryToken();
        set => _token = value;
    }

    public override AntiforgeryRequestToken? GetAntiforgeryToken()
    {
        if (_token is not null)
        {
            return _token;
        }

        var context = accessor.HttpContext;
        if (context is null || VisitorCache.Applies(context))
        {
            return null;
        }

        var tokens = context.Response.HasStarted ? antiforgery.GetTokens(context) : antiforgery.GetAndStoreTokens(context);
        return tokens.RequestToken is null ? null : _token = new AntiforgeryRequestToken(tokens.RequestToken, tokens.FormFieldName);
    }
}
