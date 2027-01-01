namespace Lt2.Api.Contracts.Appeals;

/// <summary>A member with a public profile whom a text may mention (design 8.36): the name, and the beginning of "Apie mane" to tell namesakes apart.</summary>
public sealed record BillPersonResponse(string ProfileId, string Name, string? About);

/// <summary>Those who wrote on the bill, the latest first, or, asked with words, the first <see cref="PersonMentionLimits.Found"/> found by name.</summary>
public sealed record BillPeopleResponse(IReadOnlyList<BillPersonResponse> Items);
