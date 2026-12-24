using Lt2.Api.Contracts.Me;

namespace Lt2.Web.Services;

/// <summary>
/// Where a server-rendered form that stands on every page posts: back to the page it is on, with its query, as Blazor does by
/// itself. On the return page of an identity confirmation the query is the provider's answer, which the page's HTML never
/// repeats (design 6.8), so there it is the path alone.
/// </summary>
public static class FormAddress
{
    public static string Of(string address)
    {
        var uri = new Uri(address, UriKind.Absolute);
        return uri.AbsolutePath.TrimEnd('/') == IdentityRoutes.ReturnPage ? IdentityRoutes.ReturnPage : uri.PathAndQuery;
    }
}
