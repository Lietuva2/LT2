using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;

namespace Lt2.Notifications.Push;

/// <summary>
/// The site's own key towards the push services (design 8.34; VAPID, RFC 8292): a P-256 private key of 32 bytes, base64, in the
/// secret <c>push_private_key</c> (<c>Push:PrivateKey</c>). A browser subscribes to the public half, so only messages signed with
/// this key reach it: a changed key ends every subscription. Without it, or without the site's address (<c>Site:Address</c>: a
/// notification opens a full address, and the services are told whom to ask), the site offers no phone notifications.
/// </summary>
internal sealed class PushKeys
{
    public const string ConfigurationKey = "Push:PrivateKey";

    private readonly ECParameters? _key;

    public PushKeys(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        Site = configuration[$"{SiteOptions.Section}:{nameof(SiteOptions.Address)}"]?.Trim() ?? "";
        if (Site.Length == 0 || configuration[ConfigurationKey] is not { } text || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = Convert.FromBase64String(text.Trim()) });
            _key = key.ExportParameters(includePrivateParameters: true);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            // Never the value, nor an exception that may quote it.
            throw new InvalidOperationException($"{ConfigurationKey} must be a P-256 private key: 32 bytes, base64 (deploy/init-secrets.py makes one).");
        }

        PublicKey = Base64Url.EncodeToString(WebPush.Point(_key.Value.Q));
    }

    /// <summary>The site's address (<see cref="SiteOptions"/>).</summary>
    public string Site { get; }

    /// <summary>The public key a browser subscribes to (base64url of the uncompressed point); null when the site has no key.</summary>
    public string? PublicKey { get; }

    /// <summary>
    /// The <c>Authorization</c> header's value for one push service (RFC 8292): a token for its origin, signed with the site's key,
    /// good for <see cref="TokenLifetime"/>, naming the site's address as whom to ask.
    /// </summary>
    public string Authorization(Uri endpoint, string subject, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        using var key = ECDsa.Create(_key ?? throw new InvalidOperationException($"{ConfigurationKey} is not set."));
        var claims = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["aud"] = endpoint.GetLeftPart(UriPartial.Authority),
            ["exp"] = (now + TokenLifetime).ToUnixTimeSeconds(),
            ["sub"] = subject,
        });
        var signed = Base64Url.EncodeToString("""{"typ":"JWT","alg":"ES256"}"""u8) + "." + Base64Url.EncodeToString(claims);
        var signature = key.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={signed}.{Base64Url.EncodeToString(signature)}, k={PublicKey}";
    }

    /// <summary>The services take a token of at most a day; half of it leaves room for clocks that differ.</summary>
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(12);
}

/// <summary>
/// A push message's encryption (RFC 8291, with the <c>aes128gcm</c> coding of RFC 8188): only the browser that gave the keys can
/// read it; the push service sees its size and when it went. Written here on the base library, as the bot check is.
/// </summary>
internal static class WebPush
{
    /// <summary>The longest text one message holds: the services take bodies of 4096 bytes, of which the coding uses 103.</summary>
    public const int MaxTextBytes = 3993;

    private const int RecordSize = 4096;
    private const int SaltLength = 16;
    private const int TagLength = 16;

    /// <summary>Whether a browser's keys can be used: a point on P-256 and a secret of 16 bytes.</summary>
    public static bool AreKeys(byte[]? p256dh, byte[]? auth)
    {
        if (p256dh is null || auth is not { Length: 16 })
        {
            return false;
        }

        try
        {
            using var key = Import(p256dh);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>The body to send for <paramref name="text"/>, with a key and a salt of its own.</summary>
    public static byte[] Encrypt(byte[] text, byte[] p256dh, byte[] auth)
    {
        using var mine = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(text, p256dh, auth, mine, RandomNumberGenerator.GetBytes(SaltLength));
    }

    /// <summary>As above with a given key and salt, for the standard's own example.</summary>
    internal static byte[] Encrypt(byte[] text, byte[] p256dh, byte[] auth, ECDiffieHellman mine, byte[] salt)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(text.Length, MaxTextBytes);
        using var theirs = Import(p256dh);
        var point = Point(mine.ExportParameters(includePrivateParameters: false).Q);
        var secret = mine.DeriveRawSecretAgreement(theirs.PublicKey);
        var material = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, auth, [.. "WebPush: info\0"u8, .. p256dh, .. point]);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, material, 16, salt, [.. "Content-Encoding: aes128gcm\0"u8]);
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, material, 12, salt, [.. "Content-Encoding: nonce\0"u8]);

        // One record, the last one: the text and its delimiter 2, no padding.
        byte[] plain = [.. text, 2];
        var header = SaltLength + 4 + 1 + point.Length;
        var body = new byte[header + plain.Length + TagLength];
        salt.CopyTo(body, 0);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(SaltLength), RecordSize);
        body[SaltLength + 4] = (byte)point.Length;
        point.CopyTo(body, SaltLength + 5);
        using var aes = new AesGcm(key, TagLength);
        aes.Encrypt(nonce, plain, body.AsSpan(header, plain.Length), body.AsSpan(header + plain.Length));
        return body;
    }

    /// <summary>A point as the standards write it: 4, then x and y of 32 bytes each.</summary>
    internal static byte[] Point(ECPoint q) => [4, .. q.X!, .. q.Y!];

    private static ECDiffieHellman Import(byte[] point)
    {
        if (point is not { Length: 65 } || point[0] != 4)
        {
            throw new CryptographicException("Not an uncompressed P-256 point.");
        }

        return ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..] } });
    }
}
