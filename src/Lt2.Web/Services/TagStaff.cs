using Lt2.Api.Contracts.Me;
using Lt2.Appeals;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Endpoints.Moderation;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>
/// The moderators' page of the tags (design 8.13.5), which is server-rendered forms alone, with no endpoint and no client (AGENTS.md, "The API is complete", the
/// exception for new pages): the checks an endpoint would make stand here.
/// </summary>
internal sealed class TagStaff(ITagModeration tags, IIdentityModule identity, ErrorMapper errors, IHttpContextAccessor accessor)
{
    public ITagModeration Tags => tags;

    public Task<bool> IsAllowedAsync() => ServerStaff.IsAllowedAsync(accessor, Policies.Moderator);

    /// <summary>The action by the moderator of the request, refused without the role in a staff-passkey session or with the terms of use not accepted.</summary>
    public async Task<Result<T>> ActAsync<T>(HttpContext http, Func<StaffActor, Task<Result<T>>> act)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(act);
        if (!await IsAllowedAsync())
        {
            return Error.Forbidden("forbidden");
        }

        return await identity.TermsRequiredAsync(http.User, http.RequestAborted)
            ? Error.Forbidden(TermsOfUse.RequiredCode)
            : await act(await ModeratorEndpoint.ModeratorAsync(http));
    }

    public string TextOf(Error error) => errors.ToProblem(error).Detail ?? "";
}
