using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;

namespace Lt2.Web.Previews;

/// <summary>
/// Serves a shared list's link-preview image (design 8.22.5; owner, 2027-01-02) at <c>/img/lists/{card}/{signature}.png</c>: drawn when
/// first asked for and kept in memory (bounded), as <see cref="BillPreviewImages"/> does a bill's. A list has no number to read it by, so
/// its address carries the words to draw, signed: only what a page of this site wrote is ever drawn, and nobody can have the site's picture
/// say something else. The address changes with the picture. One signed with another key leads to the site's own image.
/// </summary>
internal sealed class ListPreviewImages(IConfiguration configuration) : IDisposable
{
    /// <summary>Raised when the drawing itself changes, so every image gets a new address.</summary>
    private const int Drawing = 1;

    /// <summary>Longer than any card a page writes; a longer one is not looked at.</summary>
    private const int MaxLength = 3000;

    /// <summary>About 300 images of some 30 KB.</summary>
    private const long CacheBytes = 10 * 1024 * 1024;

    private readonly MemoryCache _images = new(new MemoryCacheOptions { SizeLimit = CacheBytes });

    /// <summary>The key of the addresses' hashes, for a purpose of its own; without one a key for the host's lifetime, after which a picture asked for again is the site's own.</summary>
    private readonly byte[] _key = configuration["Security:IpHashKey"] is { } set && set.Trim() is { Length: > 0 } key
        ? HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), "list-preview-image"u8)
        : RandomNumberGenerator.GetBytes(32);

    /// <summary>The image's address on this site: under <c>/img</c>, which other sites may fetch.</summary>
    public string PathOf(ListPreview list)
    {
        var card = ListCard.Of(list);
        var words = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(string.Join('\n', new[] { card.Label, card.Title, card.Detail, card.Call }.Select(l => l?.ReplaceLineEndings(" ")))));
        return $"/img/lists/{words}/{SignatureOf(words)}.png";
    }

    private string SignatureOf(string words) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(FormattableString.Invariant($"{Drawing}\n{words}"))))[..32];

    /// <summary>The image of an address this site wrote; null for any other.</summary>
    public byte[]? ImageOf(string words, string signature)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(signature);
        if (words.Length > MaxLength || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(signature), Encoding.ASCII.GetBytes(SignatureOf(words))))
        {
            return null;
        }

        if (_images.TryGetValue(words, out byte[]? kept) && kept is not null)
        {
            return kept;
        }

        var lines = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(words)).Split('\n').Select(l => l.Length == 0 ? null : l).ToArray();
        var png = ListPreviewImage.Draw(new ListCard(lines[0], lines[1] ?? "", lines[2], lines[3]));
        _images.Set(words, png, new MemoryCacheEntryOptions { Size = png.Length, SlidingExpiration = TimeSpan.FromDays(7) });
        return png;
    }

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapMethods("/img/lists/{words}/{signature}.png", [HttpMethods.Get, HttpMethods.Head], (string words, string signature, HttpContext http, ListPreviewImages images) =>
            {
                if (images.ImageOf(words, signature) is not { } png)
                {
                    http.Response.Headers.CacheControl = "no-cache";
                    return Results.Redirect("/" + Components.Layout.LinkPreviewText.Image);
                }

                http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                return Results.File(png, "image/png");
            })
            // Like the static files, the image needs no person: answered by the routing step, before the session is looked up.
            .ShortCircuit()
            .ExcludeFromDescription();

    public void Dispose() => _images.Dispose();
}
