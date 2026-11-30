using Lt2.Api.Contracts;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Auth;

/// <summary><c>POST /api/v1/auth/sign-out</c>: ends the current session (its row is deleted) and clears the cookie; the handler (<see cref="AuthWrites.SignOutAsync"/>) is shared with the server-rendered "Atsijungti" (<c>ServerAuthApi</c>, <c>SignOutForm</c>).</summary>
internal static class SignOutEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapPost(ApiEndpoints.Relative(ApiRoutes.Auth.SignOut), HandleAsync)
            .WithName("SignOut")
            .WithTags("Auth")
            .Produces(StatusCodes.Status204NoContent);

    private static async Task<NoContent> HandleAsync(HttpContext http, AuthWrites writes)
    {
        await writes.SignOutAsync(http.User);
        return TypedResults.NoContent();
    }
}
