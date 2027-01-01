using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Statistics;

/// <summary>A membership as <see cref="OutsideFactionsRule"/> reads it: the body's name and kind, and the MP's role in it.</summary>
internal readonly record struct OtherMembership(string Body, BodyKind Kind, string Role, DateOnly From, DateOnly? To);

/// <summary>
/// Where a sitting MP of no faction stands today, for the profile's first tag and the list of MPs (design 7.3): the Speaker, who may
/// belong to no faction, by the post; otherwise the mixed group, which is a group and not a faction (design 7.1).
/// </summary>
internal static class OutsideFactionsRule
{
    public const string Speaker = "Seimo Pirmininkas";

    public const string SpeakerFeminine = "Seimo Pirmininkė";

    /// <summary>What the mixed group's name begins with ("Mišri Seimo narių grupė"); friendship groups and delegations share its kind.</summary>
    public const string MixedGroup = "Mišri ";

    /// <summary>The Speaker's post, or the mixed group's name, as the open data gives it; null when the MP has neither today.</summary>
    public static string? Place(IEnumerable<OtherMembership> memberships, DateOnly today)
    {
        var current = memberships.Where(m => m.From <= today && (m.To is null || m.To >= today)).ToList();
        return current.Where(m => m.Role is Speaker or SpeakerFeminine).Select(m => m.Role).FirstOrDefault()
            ?? current.Where(m => m.Kind == BodyKind.Group && m.Body.StartsWith(MixedGroup, StringComparison.Ordinal)).Select(m => m.Body).FirstOrDefault();
    }
}
