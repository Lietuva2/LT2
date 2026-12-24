using Lt2.Vocabulary;

namespace Lt2.Identity.Domain;

/// <summary>The rules of confirming an identity (design 6.2) that need nothing but numbers and times.</summary>
internal static class PersonConfirmationRules
{
    /// <summary>How long the person may be at the provider: long enough to find a phone, short enough to forget.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    /// <summary>The age below which nobody is confirmed, and the one thing the provider is asked about the birth date.</summary>
    public const int AdultAge = 18;

    /// <summary>Whether the birthday that makes an adult has come (a birthday on 29 February comes on 1 March).</summary>
    public static bool IsAdult(DateOnly born, DateOnly today) =>
        today.Year - born.Year - (today.Month < born.Month || (today.Month == born.Month && today.Day < born.Day) ? 1 : 0) >= AdultAge;

    /// <summary>
    /// The account's level (<see cref="VerificationLevels"/>): a confirmed person whatever became of the address, else a proven address.
    /// Worked out when it is read and stored nowhere, since either may come or go without the other.
    /// </summary>
    public static string LevelOf(bool confirmed, bool emailProven) =>
        confirmed ? VerificationLevels.Person : emailProven ? VerificationLevels.Email : VerificationLevels.None;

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
