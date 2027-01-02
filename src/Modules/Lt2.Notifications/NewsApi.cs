using System.Globalization;
using Lt2.SharedKernel;

namespace Lt2.Notifications;

// Design 8.35.1: "Naujienos" of "Veikla", one member's own news. The bills' titles and the texts are joined by the host.

/// <summary>What a piece of news is about: a kind of <see cref="NewsTargets"/> and the id it has there.</summary>
public sealed record NewsTarget(string Kind, string Id)
{
    /// <summary>The id of a text or a proposal.</summary>
    public Guid TextId => Guid.ParseExact(Id, "N");

    public static NewsTarget Of(string kind, Guid id) => new(kind, id.ToString("N", CultureInfo.InvariantCulture));

    public static NewsTarget Bill(string number) => new(NewsTargets.Bill, number);
}

/// <summary>One thing that happened, with the facts of its kind.</summary>
/// <param name="Kind">One of <see cref="NewsKinds"/>.</param>
/// <param name="At">When it happened, or when the site first had it.</param>
public sealed record NewsItem(string Kind, DateTimeOffset At, string BillNumber, NewsTarget Target)
{
    /// <summary>What the page tells the server was seen (design 8.35.4): a text's own code, or one for each event the news gathers.</summary>
    public IReadOnlyList<Guid> Codes { get => codes ?? [Lt2.Notifications.Follows.NewsCodes.Text(Target.TextId)]; init => codes = value; }

    private readonly IReadOnlyList<Guid>? codes;

    /// <summary>The code of what a text says now, once it was edited in public (<see cref="SeenTexts.RevisionOf"/>); it is among <see cref="Codes"/>.</summary>
    public Guid? Revision { get; init; }

    /// <summary>
    /// What must have stood on the screen for it to be seen: an edited text as it says now, as on its bill's page (<see cref="SeenTexts.Has"/>; its own code, for the
    /// emails, may be gone from the records before); of everything else all its codes.
    /// </summary>
    internal IReadOnlyList<Guid> SeenBy => Revision is { } revision ? [revision] : Codes;

    /// <summary>It has not stood on the person's screen yet, or not all of it.</summary>
    public bool Unseen { get; init; }

    /// <summary>It is marked "Neskaityta": unseen, by someone who has seen other news.</summary>
    public bool New { get; init; }

    public PlannedDate? Planned { get; init; }

    public BillCommitteeDay? Committee { get; init; }

    public StageVoteFacts? Vote { get; init; }

    /// <summary>How the MPs the person follows voted; empty when they follow none, or the vote has no results by person.</summary>
    public IReadOnlyList<MpBallot> Mps { get; init; } = [];

    public RecordClosureFacts? Closure { get; init; }

    /// <summary>How many proposals were registered.</summary>
    public int Count { get; init; }

    /// <summary>The first of the registered proposals that have a title, when the news is of a bill's proposals; of a text that names the MP's proposals, those.</summary>
    public IReadOnlyList<NamedProposal> Proposals { get; init; } = [];

    public ProposalNewsOf? Proposal { get; init; }

    /// <summary>The MP who answered.</summary>
    public long? SeimasPersonId { get; init; }

    public MpFacts? Mp { get; init; }

    public string? Faction { get; init; }

    public OrganisationFacts? Organisation { get; init; }

    public FollowedMember? Member { get; init; }
}

/// <param name="Choice">One of <see cref="BallotChoices"/>.</param>
public sealed record MpBallot(MpFacts Mp, string Choice);

/// <summary>What became of a proposal the person supports, or the MP they speak for made, with the proposal's title.</summary>
public sealed record ProposalNewsOf(string Title, bool ByAi, ProposalNewsLine Line);

/// <summary>A registered proposal by its readable title.</summary>
public sealed record NamedProposal(Guid Id, string Title, bool ByAi);

/// <param name="Bills">One entry a bill, the one with the newest news first.</param>
/// <param name="More">The period has news of more bills.</param>
/// <param name="FollowsAnything">Whether the person follows anything at all, for the words of an empty page.</param>
public sealed record NewsPage(IReadOnlyList<BillFeedEntry<NewsItem>> Bills, bool More, bool FollowsAnything)
{
    /// <summary>The person speaks for an MP, whose bills, proposals and answers are in the news too.</summary>
    public bool OfMp { get; init; }

    /// <summary>The bills that MP initiated, of any time.</summary>
    public IReadOnlySet<string> Initiated { get; init; } = new HashSet<string>();

    /// <summary>The bills of <see cref="Bills"/> whose news came by a tag the person follows (design 8.11.9), each with those of its tags.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ByTags { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>The person has seen something in the period, so what they have not is marked "Neskaityta" and can be asked for alone.</summary>
    public bool Marks { get; init; }

    /// <summary>The page has only what is marked "Neskaityta" (<see cref="NewsRead.OnlyNew"/>).</summary>
    public bool OnlyNew { get; init; }

    /// <summary>When the visit began, for the page's links (<see cref="NewsRead.Visit"/>).</summary>
    public DateTimeOffset Visit { get; init; }

    /// <summary>Open bills like the ones whose news the person gets (design 8.35.5), for after the last of <see cref="Bills"/>; kept nowhere.</summary>
    public IReadOnlyList<SimilarBill> Similar { get; init; } = [];

    /// <summary>Open bills that are not the person's in any way, nor in <see cref="Similar"/>, for after the last of <see cref="Bills"/>; neither seen nor unseen.</summary>
    public IReadOnlyList<BillFeedEntry<NewsItem>> Active { get; init; } = [];
}

/// <summary>What of a member's news a page shows (design 8.35.1, 8.35.4).</summary>
/// <param name="Take">How many bills, those with the newest news.</param>
/// <param name="OnlyNew">Only what is marked "Neskaityta"; not heeded for who has seen nothing yet, and so has no marks.</param>
/// <param name="Visit">When the person opened the page this one continues, as its "Rodyti daugiau" says: what they have seen since is still marked. Null or over an hour old: this is a new visit.</param>
public sealed record NewsRead(int Take, bool OnlyNew = false, DateTimeOffset? Visit = null);

/// <summary>A text that is news to a member and has not stood on their screen, with the codes it is kept by once it has.</summary>
/// <param name="Revision">What it says now, when it was edited (<see cref="SeenTexts.RevisionOf"/>).</param>
public sealed record UnseenText(Guid Id, IReadOnlyList<Guid> Codes, Guid? Revision)
{
    /// <summary>A text by its own codes alone, whatever it is news by.</summary>
    public static UnseenText Of(Guid id, Guid? revision) => new(id, SeenTexts.CodesOf(id, revision), revision);
}

public interface INewsFeed
{
    /// <summary>The last 30 days' news of what the member follows, writes about and supports, by bill.</summary>
    Task<NewsPage> OfMemberAsync(Guid userId, NewsRead read, CancellationToken cancellationToken);

    /// <summary>The texts on one bill that are in the member's news and unseen, whether they follow the bill or not: its page then tells which stood on the screen there (design 8.35.4).</summary>
    Task<IReadOnlyList<UnseenText>> UnseenTextsOnAsync(Guid userId, string billNumber, CancellationToken cancellationToken);

    /// <summary>What the member has seen, for whoever says which texts are new to them (design 8.11.8).</summary>
    Task<SeenTexts> SeenTextsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>These stood on the member's screen (design 8.35.4), by their <see cref="NewsItem.Codes"/>; kept 30 days.</summary>
    Task SeenAsync(Guid userId, IReadOnlyCollection<Guid> codes, CancellationToken cancellationToken);

    /// <summary>"Man neaktualu" (design 8.35.5): the bill is not suggested to the member again, among the similar ones or the active, until they take it back or follow it.</summary>
    Task<Result<Unit>> HideSimilarAsync(Guid userId, string billNumber, CancellationToken cancellationToken);

    /// <summary>Takes "Man neaktualu" back.</summary>
    Task<Result<Unit>> ShowSimilarAsync(Guid userId, string billNumber, CancellationToken cancellationToken);
}
