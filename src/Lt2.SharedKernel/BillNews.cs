using System.Security.Cryptography;
using System.Text;

namespace Lt2.SharedKernel;

/// <summary>
/// How many texts on a followed bill are new to one member (design 8.11.8): arguments, comments, organisations' statements and
/// MPs' responses made public or changed after the member last opened the bill's page; never their own, never hidden ones.
/// </summary>
public sealed record BillNewsCounts(int Reasons, int Comments, int Statements, int Responses)
{
    public static readonly BillNewsCounts None = new(0, 0, 0, 0);

    public bool Any => Reasons + Comments + Statements + Responses > 0;
}

/// <summary>A comment new to the member, with the text it stands under (<c>reason</c>, <c>statement</c>, <c>response</c>).</summary>
public sealed record NewComment(Guid Id, string TargetKind, Guid TargetId);

/// <summary>The texts on one bill new to one member (design 8.11.8), by id, for the marks on the bill's page.</summary>
public sealed record BillNews(IReadOnlyList<Guid> Reasons, IReadOnlyList<NewComment> Comments, IReadOnlyList<Guid> Statements, IReadOnlyList<Guid> Responses)
{
    public static readonly BillNews None = new([], [], [], []);

    public bool Any => Counts.Any;

    public BillNewsCounts Counts => new(Reasons.Count, Comments.Count, Statements.Count, Responses.Count);
}

/// <summary>
/// Which texts have stood on one member's screen, and when (design 8.35.4), by codes that name nothing by themselves: kept by Notifications, asked by
/// whoever says what is new to the member. A text changed since is new again.
/// </summary>
public sealed class SeenTexts(IReadOnlyDictionary<Guid, DateTimeOffset> at)
{
    /// <summary>The code a text (an argument, a comment, a statement, a response) is kept by.</summary>
    public static Guid CodeOf(Guid textId) => Hash(FormattableString.Invariant($"text|{textId:N}"));

    /// <summary>Half a SHA-256 of what a thing is.</summary>
    public static Guid Hash(string what) => new(SHA256.HashData(Encoding.UTF8.GetBytes(what)).AsSpan(0, 16));

    /// <param name="changed">When the text was made public, or last changed.</param>
    public bool Has(Guid textId, DateTimeOffset changed) => at.TryGetValue(CodeOf(textId), out var seen) && seen >= changed;
}

/// <summary>An argument a bill's page shows, by when it was made public; the author only so that nobody is told of their own (design 8.24.2).</summary>
public sealed record PublishedArgument(Guid Id, string BillNumber, DateTimeOffset PublishedAt, Guid AuthorUserId);

/// <summary>
/// What is new on the bills a member follows (design 8.11.8), implemented by Appeals: the texts its bill's page shows that were
/// made public or changed after the given moment, the member's own excluded (what they wrote, their organisations' statements and
/// comments, the responses and comments of the MP they speak for) and what stood on their screen since (<see cref="SeenTexts"/>). Asked by the host with the moments Notifications keeps on the
/// member's follows; the answer is the member's own and is never kept.
/// </summary>
public interface IBillNews
{
    /// <summary>One bill's new texts since <paramref name="since"/>, for the marks on its page.</summary>
    Task<BillNews> OnBillAsync(Guid userId, string billNumber, DateTimeOffset since, SeenTexts seen, CancellationToken cancellationToken);

    /// <summary>
    /// The counts for many bills, each since its own moment, in a fixed number of queries whatever the number of bills; a bill
    /// with nothing new is left out.
    /// </summary>
    Task<IReadOnlyDictionary<string, BillNewsCounts>> CountsAsync(Guid userId, IReadOnlyDictionary<string, DateTimeOffset> since, SeenTexts seen, CancellationToken cancellationToken);

    /// <summary>
    /// The shown arguments on the given bills made public after <paramref name="since"/> and up to <paramref name="until"/>, that moment included, for the
    /// counts in the emails of everyone who follows them (design 8.24.2): one read for all of them, whoever is told.
    /// </summary>
    Task<IReadOnlyList<PublishedArgument>> ArgumentsAsync(
        IReadOnlyCollection<string> billNumbers, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken);
}
