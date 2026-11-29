using System.Globalization;

namespace Lt2.Vocabulary;

public static class VoteLinks
{
    public static string Page(long voteId) => "/seimas/balsavimai/" + voteId.ToString(CultureInfo.InvariantCulture);
}
