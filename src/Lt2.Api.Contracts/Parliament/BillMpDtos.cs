namespace Lt2.Api.Contracts.Parliament;

/// <summary>An MP whose mandate has not ended, as the list to mention from shows them (design 8.36): the faction, and whether they initiated the bill.</summary>
public sealed record BillMpResponse(string Slug, string FirstName, string LastName, string? Faction, bool Initiator);

/// <summary>The MPs a text about a bill may mention: its initiators in the source's order, then the others by last name.</summary>
public sealed record BillMpsResponse(IReadOnlyList<BillMpResponse> Items);
