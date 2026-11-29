using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lt2.Identity.Application.Staff;

/// <summary>
/// ASP.NET Core Identity's sign-in manager, registered in its place, whose <see cref="CanSignInAsync"/> also refuses a locked
/// account (design 8.3, <see cref="AccountLocks"/>). Every passkey ceremony (<see cref="Passkeys.PasskeyCeremony"/>) and every
/// code or link sign-in asks it, so none can sign a locked account in, whatever answer the flow then gives.
/// </summary>
internal sealed class LockAwareSignInManager : SignInManager<User>
{
    private readonly IHttpContextAccessor _contextAccessor;
    private readonly IdentityDb _db;

    public LockAwareSignInManager(
        UserManager<User> users,
        IHttpContextAccessor contextAccessor,
        IUserClaimsPrincipalFactory<User> claimsFactory,
        IOptions<IdentityOptions> options,
        ILogger<SignInManager<User>> logger,
        IAuthenticationSchemeProvider schemes,
        IUserConfirmation<User> confirmation,
        IdentityDb db)
        : base(users, contextAccessor, claimsFactory, options, logger, schemes, confirmation)
    {
        _contextAccessor = contextAccessor;
        _db = db;
    }

    public override async Task<bool> CanSignInAsync(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return await base.CanSignInAsync(user)
            && !await AccountLocks.IsLockedAsync(_db, user.Id, _contextAccessor.HttpContext?.RequestAborted ?? CancellationToken.None);
    }
}
