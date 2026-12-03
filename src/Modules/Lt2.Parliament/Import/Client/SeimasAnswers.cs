using System.Security.Cryptography;

namespace Lt2.Parliament.Import.Client;

/// <summary>
/// Design 7.2: what makes two answers to one request the same. The open data stamps most answers with the second it made
/// them (<c>suformavimo_laikas="2026-12-03 22:02:55"</c> on the root element), so two answers that hold the same data
/// differ in those bytes on every run; the stamp is left out of the fingerprint, and an answer that differs from the last
/// only in it is not stored again or parsed again.
/// </summary>
internal static class SeimasAnswers
{
    private static readonly byte[] Stamp = "suformavimo_laikas=\""u8.ToArray();

    /// <summary>How far into an answer the stamp is looked for: it is an attribute of the root element.</summary>
    private const int HeadBytes = 1024;

    /// <summary>The SHA-256 of the answer without the value of its generation stamp, as lowercase hex.</summary>
    public static string Fingerprint(ReadOnlySpan<byte> body)
    {
        var head = body[..Math.Min(body.Length, HeadBytes)];
        var at = head.IndexOf(Stamp);
        if (at < 0)
        {
            return Convert.ToHexStringLower(SHA256.HashData(body));
        }

        var valueStart = at + Stamp.Length;
        var length = body[valueStart..].IndexOf((byte)'"');
        if (length < 0)
        {
            return Convert.ToHexStringLower(SHA256.HashData(body));
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(body[..valueStart]);
        hash.AppendData(body[(valueStart + length)..]);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
