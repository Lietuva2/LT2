using System.Globalization;
using Lt2.Identity.Domain;

namespace Lt2.Identity.Application.Confirmation;

/// <summary>
/// A Lithuanian personal code as an administrator types it from a person's document (design 6.2): eleven digits, of which the first
/// says the century (and the sex), six the birth date and the last is a check digit. The person it gives is the one Smart-ID and
/// Mobile-ID would: the same country and code, so the same hash.
/// </summary>
internal static class LithuanianPersonalCode
{
    private const string Country = "LT";

    private static readonly int[] FirstWeights = [1, 2, 3, 4, 5, 6, 7, 8, 9, 1];

    private static readonly int[] SecondWeights = [3, 4, 5, 6, 7, 8, 9, 1, 2, 3];

    /// <summary>
    /// The person with this code and whether they are 18 on <paramref name="today"/>; null when the digits are not a code with a
    /// birth date (the few codes issued without one cannot say the age).
    /// </summary>
    public static ProvenPerson? Person(string typed, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(typed);
        var code = string.Concat(typed.Where(c => !char.IsWhiteSpace(c)));
        if (code.Length != 11 || !code.All(char.IsAsciiDigit) || code[0] is < '1' or > '6' || code[10] - '0' != CheckDigit(code))
        {
            return null;
        }

        var century = 1800 + ((code[0] - '1') / 2 * 100);
        return DateOnly.TryParseExact((century + int.Parse(code[1..3], CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture) + code[3..7],
                "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var born) && born <= today
            ? new ProvenPerson(Country, code, PersonConfirmationRules.IsAdult(born, today))
            : null;
    }

    private static int CheckDigit(string code)
    {
        var first = Sum(code, FirstWeights) % 11;
        return first < 10 ? first : Sum(code, SecondWeights) % 11 % 10;
    }

    private static int Sum(string code, int[] weights) => weights.Select((w, i) => w * (code[i] - '0')).Sum();
}
