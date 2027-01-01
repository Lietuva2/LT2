using Lt2.Api.Contracts.Parliament;

namespace Lt2.Web.Components.Parliament;

/// <summary>
/// "Mišri Seimo narių grupė", where the MPs of no faction sit. It is a group and not a faction (design 7.1), so it has no page and no
/// position; the profile names it where a faction would stand. Other groups (friendship groups, delegations) share its kind, so the name tells it apart.
/// </summary>
internal static class MixedGroup
{
    /// <summary>The mixed group, when the MP is in it today; otherwise null.</summary>
    public static BodyLink? Current(IEnumerable<MembershipResponse> memberships) =>
        memberships.FirstOrDefault(m => m.Current && m.Body.Kind == BodyKinds.Group && m.Body.Name.StartsWith("Mišri ", StringComparison.OrdinalIgnoreCase))?.Body;
}
