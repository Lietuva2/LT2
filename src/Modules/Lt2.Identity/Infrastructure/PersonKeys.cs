using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace Lt2.Identity.Infrastructure;

/// <summary>
/// The keyed hash of a confirmed person's personal code (design 6.2), the only trace of the code that is kept: a secret file mounted
/// into the container (<c>deploy/secrets/person_hash_key</c>, read as <c>Security:PersonHashKey</c>) and HMAC-SHA-256. Personal codes
/// are few enough to try them all, so the key is what protects them: it is in no database, backup or log. Losing or changing it
/// makes every confirmed person a stranger, able to confirm a second account. Without a key confirming is not offered.
/// </summary>
internal sealed class PersonKeys(IConfiguration configuration)
{
    public const string ConfigurationKey = "Security:PersonHashKey";

    private readonly byte[]? _key = configuration[ConfigurationKey] is { Length: > 0 } key ? Encoding.UTF8.GetBytes(key.Trim()) : null;

    public bool Configured => _key is not null;

    /// <summary>The hash kept in <c>identity.person_confirmation</c>: of the issuing country and the code, however they were spaced or cased.</summary>
    public byte[] Hash(string country, string personalCode)
    {
        ArgumentNullException.ThrowIfNull(country);
        ArgumentNullException.ThrowIfNull(personalCode);
        return HMACSHA256.HashData(
            _key ?? throw new InvalidOperationException(ConfigurationKey + " is not set."),
            Encoding.UTF8.GetBytes("person\n" + Normalise(country) + "\n" + Normalise(personalCode)));
    }

    private static string Normalise(string value) =>
        string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant();
}
