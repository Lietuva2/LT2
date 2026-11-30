using Lt2.Api.Contracts.Comments;

namespace Lt2.Web.Client.Comments;

/// <summary>
/// Who agreed with a comment, as the line under it says (design 8.23.10, owner 2026-11-30): members with a display name by
/// name, oldest agreement first, the first two on the line and all of them behind "ir dar n"; members without one only
/// counted, never listed as "Lietuva 2.0 naudotojas" one after another.
/// </summary>
/// <param name="Total">Everyone who agreed.</param>
/// <param name="Named">Those with a display name, oldest agreement first.</param>
/// <param name="Unnamed">How many have no display name.</param>
public sealed record AgreedLine(int Total, IReadOnlyList<CommentAgreerResponse> Named, int Unnamed)
{
    /// <summary>How many names the line shows before "ir dar n".</summary>
    public const int ShownNames = 2;

    /// <summary>The names on the line itself.</summary>
    public IReadOnlyList<CommentAgreerResponse> Shown => Named.Count > ShownNames ? Named.Take(ShownNames).ToList() : Named;

    /// <summary>The n of "ir dar n": everyone not named on the line, the unnamed included; 0 when the line names them all.</summary>
    public int Rest => Total - Shown.Count;

    /// <summary>Gathers the list as the API gives it (oldest agreement first; a null name is a member without one).</summary>
    public static AgreedLine Of(IReadOnlyList<CommentAgreerResponse> agreedBy)
    {
        ArgumentNullException.ThrowIfNull(agreedBy);
        var named = agreedBy.Where(a => !string.IsNullOrWhiteSpace(a.Name)).ToList();
        return new AgreedLine(agreedBy.Count, named, agreedBy.Count - named.Count);
    }
}
