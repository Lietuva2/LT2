using System.Security.Cryptography;
using System.Text;
using Lt2.SharedKernel;

namespace Lt2.Identity.Domain;

/// <summary>
/// Paying a pledge through Paysera (design 8.30.5) as pure functions: what a pledge asks for now, the sum given without a code,
/// cents to the whole euros a pledge counts in, and the webhook's signature.
/// </summary>
internal static class PaymentRules
{
    /// <summary>The fewest and most whole euros one payment without a code may be (a pledge's own limits).</summary>
    public const int GiftMin = 1;

    public const int GiftMax = PledgeRules.AmountMax;

    /// <summary>How long Paysera's payment link stays usable: one hour; the button makes a new one each time.</summary>
    public const int LinkLifetimeSeconds = 3600;

    /// <summary>
    /// Back from Paysera, the page's status poll reads a payment not yet counted back from Paysera at most this often (design 8.30.5).
    /// </summary>
    public static readonly TimeSpan ReadBackEvery = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A payment nothing was paid on is kept this long after it was started, then deleted with the daily clean-up (design 8.30.5):
    /// its link lived an hour, so nothing comes in on it later.
    /// </summary>
    public static readonly TimeSpan UnpaidKept = TimeSpan.FromDays(7);

    /// <summary>Callback identifiers already handled are kept this long, then deleted with the daily clean-up.</summary>
    public static readonly TimeSpan CallbacksKept = TimeSpan.FromDays(30);

    /// <summary>
    /// What the button asks a pledge for now, in whole euros (0: nothing): a one-time pledge what is still to come; a monthly one a
    /// month's amount, or what is left when that is less.
    /// </summary>
    public static int PayNow(int amount, string kind, int months, int paid)
    {
        var outstanding = PledgeRules.Outstanding(amount, kind, months, paid);
        return (int)Math.Min(kind == PledgeKinds.Monthly ? amount : outstanding, outstanding);
    }

    /// <summary>Whether a sum given without a code is allowed.</summary>
    public static bool IsGift(int euros) => euros is >= GiftMin and <= GiftMax;

    /// <summary>Euros to the cents Paysera takes.</summary>
    public static long Cents(int euros) => euros * 100L;

    /// <summary>Cents to whole euros, half up (as the bank statement's lines, design 8.30.1); never below 0.</summary>
    public static int Euros(long cents) => cents <= 0 ? 0 : (int)Math.Min(int.MaxValue, (cents + 50) / 100);

    /// <summary>
    /// Whether <paramref name="signature"/> (Paysera's <c>X-Paysera-Signature</c>, hex) is the HMAC-SHA256 of the raw body keyed
    /// with the client secret; compared in constant time. An empty secret or signature never matches.
    /// </summary>
    public static bool SignatureMatches(ReadOnlySpan<byte> body, string? secret, string? signature)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        byte[] given;
        try
        {
            given = Convert.FromHexString(signature.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body);
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }

    /// <summary>The hex signature of <paramref name="body"/> with <paramref name="secret"/>, as Paysera sends it (for tests and the stand-in).</summary>
    public static string Sign(ReadOnlySpan<byte> body, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    /// <summary>A new payment reference for Paysera's order (<c>purchase.reference</c>): random, without the pledge's code.</summary>
    public static string NewReference() => "LT2P-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(10));
}
