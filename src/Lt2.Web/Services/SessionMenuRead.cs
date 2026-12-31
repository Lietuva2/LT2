using Lt2.Appeals;
using Lt2.Identity;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Components.Endpoints;

namespace Lt2.Web.Services;

/// <summary>What the menu of a signed-in page offers its session (design 8.21), for the layout.</summary>
/// <param name="Staff">A staff session: the item "Moderavimas".</param>
/// <param name="Administrator">An administrator's: the administrator's screens in it too.</param>
/// <param name="StaffKeyNeeded">A staff account outside its staff session: the way to its staff passkey.</param>
/// <param name="SpeaksForMp">An MP's account or an MP's office member's: the bills they are asked about.</param>
/// <param name="TermsRequired">The terms of use in force wait to be accepted.</param>
/// <param name="Name">The person's own name, or their address while there is none, on the button of their menu.</param>
/// <param name="Organisations">The organisations the person represents now, by name; not a closed one.</param>
public sealed record MenuOffer(bool Staff, bool Administrator, bool StaffKeyNeeded, bool SpeaksForMp, bool TermsRequired, string? Name, IReadOnlyList<MenuOrganisation> Organisations)
{
    /// <summary>The MP's list is a header item of its own; in a staff session, where "Moderavimas" has that room, it stands in the account item.</summary>
    public bool MpItem => SpeaksForMp && !Staff;

    public static readonly MenuOffer Plain = new(false, false, false, false, false, null, []);
}

/// <summary>An organisation the person represents, as their menu links to it (design 8.21).</summary>
public sealed record MenuOrganisation(string Path, string Name);

/// <summary>
/// What the menu of a signed-in page offers this session (design 8.21): the staff item, an MP's bills, the terms to accept, the
/// staff passkey, the organisations the person represents. Read before the page renders, as <see cref="Lt2.Web.Components.Layout.InventedDataNotice"/> is and for the same reason: an error page and
/// a page re-executed for a status code render in one pass and cannot wait for it. The read is the one the page's own staff
/// checks share, and one of the Appeals module for the organisations, beside it. Only pages of a signed-in session ask, and those are never cached (design 6.8).
/// </summary>
internal static class SessionMenuRead
{
    private const string Key = "lt2.session-menu";

    public static IApplicationBuilder UseSessionMenu(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.User.Identity?.IsAuthenticated == true && context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null)
        {
            var identity = context.RequestServices.GetRequiredService<IIdentityModule>();
            // Side by side: each module reads with a connection of its own.
            var represented = context.User.UserId() is { } userId
                ? context.RequestServices.GetRequiredService<IOrganisations>().MineAsync(userId, context.RequestAborted)
                : Task.FromResult<IReadOnlyList<MyOrganisation>>([]);
            var reading = identity.GetSessionMenuAsync(context.User, context.RequestAborted);
            await Task.WhenAll(reading, represented);
            var menu = await reading;
            context.Items[Key] = new MenuOffer(
                menu.StaffRoles.Count > 0, menu.StaffRoles.Contains(Roles.Administrator), menu.StaffKeyNeeded, menu.SpeaksForMp, menu.TermsRequired, menu.Name,
                [.. (await represented).Where(o => o.Status != OrganisationStatuses.Closed).Select(o => new MenuOrganisation(Lt2.Web.Client.Organisations.OrganisationWords.ProfilePath(o.Slug), o.Name))]);
        }

        await next(context);
    });

    /// <summary>What was read for this request; the plain menu, without anything of the session's own, when nothing was.</summary>
    public static MenuOffer Of(HttpContext? context) =>
        context is not null && context.Items.TryGetValue(Key, out var value) && value is MenuOffer menu ? menu : MenuOffer.Plain;
}
