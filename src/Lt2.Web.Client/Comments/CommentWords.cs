using Lt2.Api.Contracts.Comments;
using Lt2.Web.Client.Appeals;
using Microsoft.Extensions.Localization;

namespace Lt2.Web.Client.Comments;

/// <summary>The words about comments that several places share.</summary>
public static class CommentWords
{
    /// <summary>The name a text is shown under (design 8.23.2), as plain words: the MP's, the organisation's or the person's display name.</summary>
    public static string Author(IStringLocalizer<AppealUi> l, CommentAuthorResponse author)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(author);
        return author.Voice switch
        {
            CommentVoices.Mp => author.Mp is { } mp ? $"{mp.FirstName} {mp.LastName}".Trim() : "",
            _ => author.Name ?? l["Comments.NoName"],
        };
    }
}
