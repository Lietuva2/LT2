// One source file, compiled twice: into Lt2.SharedKernel for the modules (what they store and compare) and, linked by
// Lt2.Api.Contracts.csproj with LT2_CONTRACTS defined, into the contracts the server, the browser and the tests share.
#if LT2_CONTRACTS
namespace Lt2.Api.Contracts.Follows;
#else
namespace Lt2.SharedKernel;
#endif

/// <summary>What a person follows (design 8.11.2, 8.14.14, 8.25.5): the kind stored on each follow and asked about by the follow button.</summary>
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
}
