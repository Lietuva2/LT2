using System.Security.Claims;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;

namespace Lt2.Identity.Application.Politicians;

/// <summary>The current session as the rules of an MP's link see it (design 8.5.4).</summary>
/// <param name="Link">The account's open link, or null.</param>
/// <param name="PasskeySession">This session was signed in with a passkey that is still on the account.</param>
internal sealed record PoliticianState(Guid UserId, SessionKeys? Session, PoliticianLink? Link, bool PasskeySession)
{
    public bool IsMp => Link?.Part == PoliticianParts.Mp;

    /// <summary>Speaking for the MP: a link and a passkey session.</summary>
    public bool MayWrite => PoliticianRules.MaySpeakForMp(Link is not null, PasskeySession);
}

/// <summary>
/// The link and the session as the database holds them for every request (design 8.5.4: a link is not a role in the
/// session), as the staff checks read them, so ending a link or removing a passkey works at the next request. Read once per
/// request with the staff rules (<see cref="SessionFactsReader"/>); a write to the Identity schema in the request makes the
/// next check read again.
/// </summary>
internal sealed class PoliticianAccess(SessionFactsReader facts)
{
    public static readonly Error PasskeyRequired = Error.Forbidden("mp.passkey-required");

    public async Task<PoliticianState?> ForAsync(ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        await facts.ForAsync(principal, cancellationToken) is { } read ? From(read) : null;

    internal static PoliticianState From(SessionFacts facts) =>
        new(facts.UserId, facts.Session, facts.Link, facts.Session is not null && facts.SessionPasskeyOnAccount);

    /// <summary>Links that have not ended.</summary>
    public static IQueryable<PoliticianLink> OpenLinks(IdentityDb db) => db.PoliticianLinks.Where(l => l.EndedAt == null);
}
