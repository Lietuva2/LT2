using System.Security.Claims;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>
/// "Tik mano" (design 8.12.5, 8.18): the bills the signed-in member of this request follows, which the bills list and the lists
/// of votes keep when the filter is on. Their own only; a request with no member's session is refused (401 without a sign-in).
/// </summary>
internal sealed class FollowedBillsOfRequest(Lt2.Notifications.IFollows follows, IHttpContextAccessor accessor)
{
    private static readonly Error SignInRequired = Error.Unauthorized("auth.required");

    public async Task<Result<IReadOnlySet<string>>> ReadAsync(CancellationToken ct)
    {
        if (accessor.HttpContext?.User.UserId() is not { } userId)
        {
            return SignInRequired;
        }

        if (!await ServerStaff.IsAllowedAsync(accessor, Policies.Member))
        {
            return Error.Forbidden("forbidden");
        }

        IReadOnlySet<string> followed = (await follows.FollowedBillsAsync(userId, ct)).Keys.ToHashSet(StringComparer.Ordinal);
        return Result<IReadOnlySet<string>>.Success(followed);
    }

    /// <summary>The search's bills (null for every bill) narrowed to <paramref name="followed"/> (null for no narrowing).</summary>
    public static IReadOnlyCollection<string>? Narrowed(IReadOnlyCollection<string>? found, IReadOnlySet<string>? followed) =>
        followed is null ? found : (found ?? (IEnumerable<string>)followed).Where(followed.Contains).Distinct(StringComparer.Ordinal).ToList();
}
