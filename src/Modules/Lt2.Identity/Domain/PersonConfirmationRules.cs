namespace Lt2.Identity.Domain;

/// <summary>The rules of confirming an identity (design 6.2) that need nothing but numbers and times.</summary>
internal static class PersonConfirmationRules
{
    /// <summary>How long the person may be at the provider: long enough to find a phone, short enough to forget.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    /// <summary>The age the provider is asked about; nothing else about the birth date is.</summary>
    public const int AdultAge = 18;

    /// <summary>Whether one more start keeps both of the day's limits: the account's own and everyone's together.</summary>
    public static bool MayStart(int accountStarts, int allStarts, int perAccount, int perDay) =>
        accountStarts < perAccount && allStarts < perDay;

    /// <summary>An attempt brings the answer back once, in time, in the account and the session that started it.</summary>
    public static bool MayComplete(PersonConfirmationAttempt attempt, Guid userId, Guid sessionId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        return attempt.UserId == userId && attempt.SessionId == sessionId && attempt.UsedAt is null && now < attempt.ExpiresAt;
    }
}
