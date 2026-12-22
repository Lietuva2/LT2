using System.Security.Claims;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>
/// "Mano", "Tik mano" (design 8.12.5, 8.18, 7.3, 8.14, 8.11.1): what the signed-in member of this request follows, which a list keeps
/// when the filter is on: bills, MPs (by slug) or organisations (by slug). Their own only; a request with no member's session
/// is refused (401 without a sign-in).
/// </summary>
internal sealed class FollowsOfRequest(Lt2.Notifications.IFollows follows, IHttpContextAccessor accessor)
{
    private static readonly Error SignInRequired = Error.Unauthorized("auth.required");

    /// <summary>The numbers of the bills the member follows.</summary>
    public async Task<Result<IReadOnlySet<string>>> BillsAsync(CancellationToken ct)
    {
        var member = await MemberAsync();
        if (!member.IsSuccess)
        {
            return member.Error!;
        }

        IReadOnlySet<string> followed = (await follows.FollowedBillsAsync(member.Value, ct)).Keys.ToHashSet(StringComparer.Ordinal);
        return Result<IReadOnlySet<string>>.Success(followed);
    }

    /// <summary>The slugs of the MPs the member follows.</summary>
    public async Task<Result<IReadOnlySet<string>>> MpsAsync(CancellationToken ct) =>
        await MineAsync(mine => mine.Mps.Select(m => m.Slug), ct);

    /// <summary>The slugs of the organisations the member follows.</summary>
    public async Task<Result<IReadOnlySet<string>>> OrganisationsAsync(CancellationToken ct) =>
        await MineAsync(mine => mine.Organisations.Select(o => o.Slug), ct);

    /// <summary>The search's keys (null for every one) narrowed to <paramref name="kept"/> (null for no narrowing).</summary>
    public static IReadOnlyCollection<string>? Narrowed(IReadOnlyCollection<string>? found, IReadOnlySet<string>? kept) =>
        kept is null ? found : (found ?? (IEnumerable<string>)kept).Where(kept.Contains).Distinct(StringComparer.Ordinal).ToList();

    private async Task<Result<IReadOnlySet<string>>> MineAsync(Func<Lt2.Notifications.MyFollows, IEnumerable<string>> keys, CancellationToken ct)
    {
        var member = await MemberAsync();
        if (!member.IsSuccess)
        {
            return member.Error!;
        }

        IReadOnlySet<string> followed = keys(await follows.MineAsync(member.Value, ct)).ToHashSet(StringComparer.Ordinal);
        return Result<IReadOnlySet<string>>.Success(followed);
    }

    private async Task<Result<Guid>> MemberAsync()
    {
        if (accessor.HttpContext?.User.UserId() is not { } userId)
        {
            return SignInRequired;
        }

        return await ServerStaff.IsAllowedAsync(accessor, Policies.Member) ? Result<Guid>.Success(userId) : Error.Forbidden("forbidden");
    }
}
