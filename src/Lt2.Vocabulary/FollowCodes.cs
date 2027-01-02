namespace Lt2.Vocabulary;

/// <summary>What a person follows (design 8.11.2, 8.11.9, 8.14.14, 8.25.5): the kind stored on each follow and asked about by the follow button.</summary>
public static class FollowKinds
{
    /// <summary>A bill; key: its number.</summary>
    public const string Bill = "bill";

    /// <summary>An MP; asked by the profile's slug, stored by the Seimas person number.</summary>
    public const string Mp = "mp";

    /// <summary>An organisation (design 8.14.14); asked by the profile's slug, stored by its id.</summary>
    public const string Organisation = "organisation";

    /// <summary>A member with a public profile (design 8.25.5); key: the public profile id. Ended when it is switched off.</summary>
    public const string Member = "member";

    /// <summary>A tag of the bills (design 8.11.9); asked by the tag, stored by the form all its writings share.</summary>
    public const string Tag = "tag";
}
