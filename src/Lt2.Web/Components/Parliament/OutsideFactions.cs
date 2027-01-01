using Lt2.Api.Contracts.Parliament;

namespace Lt2.Web.Components.Parliament;

/// <summary>
/// Where a sitting MP of no faction stands today, for the profile's first tag (design 7.3): the Speaker, who may belong to no faction,
/// by the post; otherwise "Mišri Seimo narių grupė", which is a group and not a faction (design 7.1).
/// </summary>
internal static class OutsideFactions
{
    /// <summary>The Speaker's post, or the mixed group's name, as the open data gives it; null when the MP has neither.</summary>
    public static string? Place(IEnumerable<MembershipResponse> memberships)
    {
        var current = memberships.Where(m => m.Current).ToList();
        return current.FirstOrDefault(m => m.Role is "Seimo Pirmininkas" or "Seimo Pirmininkė")?.Role
            // Other groups (friendship groups, delegations) share the mixed group's kind, so its name tells it apart.
            ?? current.FirstOrDefault(m => m.Body.Kind == BodyKinds.Group && m.Body.Name.StartsWith("Mišri ", StringComparison.OrdinalIgnoreCase))?.Body.Name;
    }
}
