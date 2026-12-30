using System.Globalization;
using Lt2.Api.Contracts.Parliament;

namespace Lt2.Web.Client.Parliament;

/// <summary>One Vilnius day of a list with its votes, latest first, each with its place in the list (1 for the first).</summary>
public sealed record VoteDay<T>(DateOnly Day, IReadOnlyList<(int Number, T Vote)> Rows);

/// <summary>
/// A page that lists votes: the history of the Seimas's votes (<see cref="Seimas"/>, design 8.18) or an MP's
/// (<see cref="OfMp"/>, design 7.3), filtered and grown alike. The state is the page's address (<c>?q=</c>, <c>?kas=</c>,
/// <c>?balsas=</c> on an MP's, <c>?iki=</c>, <c>?komitetas=</c>, <c>?aktualus=</c>, <c>?mano=</c>, <c>?rodyti=</c>); a value the
/// page would not make falls back to the default, never to an error. The votes come from the API a part at a time; this decides
/// what to ask for, how the rows fall into days, and where "Rodyti daugiau" and the link to older votes lead.
/// </summary>
/// <param name="Path">The page's path.</param>
/// <param name="First">The votes shown first.</param>
/// <param name="ListId">The id of the list's sheet, where the link to older votes lands.</param>
/// <param name="Kinds">The choices of the dropdown in its order, with their words in the address and the API's kinds; the first is the default.</param>
public sealed record VoteList(string Path, int First, string ListId, IReadOnlyList<(string Slug, string ApiKind)> Kinds)
{
    /// <summary>The votes "Rodyti daugiau" adds (owner, 2026-11-19: a list of rows, 50 a press; the last before the cap fewer).</summary>
    public const int Step = Lt2.Vocabulary.ListPaging.RowStep;

    /// <summary>The most one page shows (the API's <c>limit</c> at most); after it the link is to older votes.</summary>
    public const int Cap = VoteListQuery.MaxLimit;

    private static readonly (string, string) StageResults = ("etapai", VoteListQuery.StageResults);
    private static readonly (string, string) Adoptions = ("priemimai", VoteListQuery.Adoptions);
    private static readonly (string, string) All = ("visi", VoteListQuery.All);

    /// <summary>An MP's page is the MP's whole record unless narrowed.</summary>
    private static readonly IReadOnlyList<(string, string)> MpKinds = [All, StageResults, Adoptions];

    /// <summary>The history of the Seimas's votes.</summary>
    public static VoteList Seimas { get; } = new("/seimas/balsavimai", 30, "votes", [StageResults, Adoptions, All]);

    /// <summary>The MP's votes.</summary>
    public static VoteList OfMp(string slug) => new("/p/" + Uri.EscapeDataString(slug) + "/balsavimai", 50, "mp-votes", MpKinds);

    /// <summary>
    /// The MP's ballots in the order of the links, with their words in the address, as the ballot list's (design 8.17); kept
    /// here, as <c>BallotList</c> needs the Lithuanian collation that only the server has.
    /// </summary>
    private static readonly IReadOnlyList<(string Choice, string Slug)> Ballots =
        [(BallotChoices.For, "uz"), (BallotChoices.Against, "pries"), (BallotChoices.Abstain, "susilaike"), (BallotChoices.DidNotVote, "nebalsavo")];

    /// <summary>The word of a ballot in the address ("uz"), null for all.</summary>
    public static string? SlugOf(string? choice) => Ballots.Where(c => c.Choice == choice).Select(c => c.Slug).FirstOrDefault();

    public string DefaultKind => Kinds[0].Slug;

    /// <summary>The page with every vote, for the profile's "Visi balsavimai": it opens with the votes on the marked bills (design 8.18).</summary>
    public string Whole => Path + "?" + BroadInterestOnly.Part(false);

    /// <summary>The state from the address; anything the page would not make is the default.</summary>
    public VoteListState Read(
        string? q = null, string? kindSlug = null, string? until = null, string? show = null, string? mine = null, string? committee = null, string? broadInterest = null,
        string? ballot = null) =>
        new(this,
            VoteListQuery.Query(q),
            Kinds.Any(k => k.Slug == kindSlug) ? kindSlug! : DefaultKind,
            VoteListQuery.Until(until),
            int.TryParse(show, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= First && n <= Cap ? n : First,
            mine == MineOnly.Value,
            string.IsNullOrWhiteSpace(committee) ? null : committee.Trim(),
            BroadInterestOnly.Read(broadInterest),
            Ballots.Where(c => c.Slug == ballot).Select(c => c.Choice).FirstOrDefault());

    /// <summary>The votes by Vilnius day, newest day first, each day once (the votes come newest first).</summary>
    public static IReadOnlyList<VoteDay<T>> Days<T>(IReadOnlyList<T> votes, Func<T, DateTimeOffset> heldAt)
    {
        ArgumentNullException.ThrowIfNull(votes);
        return votes
            .Select((v, i) => (Number: i + 1, Vote: v))
            .GroupBy(r => Display.DayOf(heldAt(r.Vote)))
            .Select(g => new VoteDay<T>(g.Key, g.ToList()))
            .ToList();
    }

    /// <summary>The id of the <paramref name="number"/>-th row.</summary>
    public static string Row(int number) => "vote-" + number.ToString(CultureInfo.InvariantCulture);
}

/// <summary>What the votes of a list are when no part of them is chosen, for the words of the link to them (design 8.18).</summary>
public enum VotesWhole
{
    /// <summary>Every vote of the page.</summary>
    Every,

    /// <summary>Every stage result, which the history opens with: not every vote.</summary>
    StageResults,

    /// <summary>What a search or a filter finds.</summary>
    Found,
}

/// <summary>What a list of votes shows, as its address says it (<see cref="VoteList.Read"/>).</summary>
/// <param name="List">The page.</param>
/// <param name="Query">The search as used (trimmed), null when none.</param>
/// <param name="Kind">The word of the votes chosen in the address (<c>etapai</c>, <c>priemimai</c>, <c>visi</c>).</param>
/// <param name="Until">The last day shown, null for "up to the latest vote".</param>
/// <param name="Shown">How many votes to show.</param>
/// <param name="Mine">"Mano" (<c>mano=taip</c>): only votes on the bills the signed-in member follows; <paramref name="BroadInterest"/> does not count then.</param>
/// <param name="Committee">The bills' main committee (<c>komitetas=</c>, a slug the page checked), null for every committee.</param>
/// <param name="BroadInterest">
/// "Aktualūs" (<c>aktualus</c>, design 8.13.4): only votes on the bills so marked, or every vote; null while the address
/// does not say (<see cref="OpensMarked"/>).
/// </param>
/// <param name="Choice">On an MP's page the ballot chosen, an API code (<c>BallotChoices</c>), null for every vote.</param>
public sealed record VoteListState(
    VoteList List, string? Query, string Kind, DateOnly? Until, int Shown, bool Mine = false, string? Committee = null, bool? BroadInterest = null, string? Choice = null)
{
    /// <summary>The kind as the API names it.</summary>
    public string ApiKind => List.Kinds.First(k => k.Slug == Kind).ApiKind;

    /// <summary>How many of the form's filters beyond the search are set ("Filtrai (n)"): the kind, the day, the committee.</summary>
    public int Active => (Kind != List.DefaultKind ? 1 : 0) + (Until is not null ? 1 : 0) + (Committee is not null ? 1 : 0);

    /// <summary>Anything chosen in the form or the ballot's links (a search, a kind other than the default, a day, a committee, a ballot).</summary>
    public bool Filtered => Query is not null || Active > 0 || Choice is not null;

    /// <summary>What all of the list's votes are: every one or every stage result while only the kind is chosen, else what is found.</summary>
    public VotesWhole Whole =>
        Query is not null || Until is not null || Committee is not null || Choice is not null ? VotesWhole.Found
        : ApiKind switch
        {
            VoteListQuery.All => VotesWhole.Every,
            VoteListQuery.StageResults => VotesWhole.StageResults,
            _ => VotesWhole.Found,
        };

    /// <summary>
    /// What the list shows when the address does not say: the votes on the marked bills (owner, 2026-12-22), or every vote once
    /// there is a search or a filter, which look in all of them; the ballot is a way through the list, not a filter.
    /// </summary>
    public bool OpensMarked => Query is null && Active == 0;

    /// <summary>The state with what the list opens with said in it, for the request and the links.</summary>
    public VoteListState Opened =>
        Mine ? this with { BroadInterest = null }
        : BroadInterest is null && OpensMarked ? this with { BroadInterest = true }
        : this;

    /// <summary>The part of the list shown (design 8.12.5): the votes on the marked bills, on the member's own, or every vote.</summary>
    public ListPart Part => Mine ? ListPart.Mine : BroadInterest == true ? ListPart.Marked : ListPart.All;

    /// <summary>The address of the same list with another part, from its first rows.</summary>
    public string WithPart(ListPart part) =>
        (this with { Mine = part == ListPart.Mine, BroadInterest = part switch { ListPart.Marked => true, ListPart.All => false, _ => null }, Shown = List.First }).Address();

    /// <summary>The address of the same votes with another ballot, from the first rows.</summary>
    public string WithBallot(string? choice) => (this with { Choice = choice, Shown = List.First }).Address();

    /// <summary>The address of the list without its search, filters and ballot, "Mano" staying.</summary>
    public string Cleared => List.Read(mine: Mine ? MineOnly.Value : null).Address();

    /// <summary>The page's address with this state, landing on <paramref name="fragment"/>; defaults are left out.</summary>
    public string Address(string? fragment = null)
    {
        var parts = new List<string>();
        if (Query is { } q)
        {
            parts.Add("q=" + Uri.EscapeDataString(q));
        }

        if (Kind != List.DefaultKind)
        {
            parts.Add("kas=" + Kind);
        }

        if (VoteList.SlugOf(Choice) is { } ballot)
        {
            parts.Add("balsas=" + ballot);
        }

        if (Until is { } until)
        {
            parts.Add("iki=" + Display.Day(until));
        }

        if (Committee is { } committee)
        {
            parts.Add("komitetas=" + Uri.EscapeDataString(committee));
        }

        if (Mine)
        {
            parts.Add(MineOnly.Parameter + "=" + MineOnly.Value);
        }
        else if (BroadInterest is { } marked && marked != OpensMarked)
        {
            parts.Add(BroadInterestOnly.Part(marked));
        }

        if (Shown != List.First)
        {
            parts.Add("rodyti=" + Shown.ToString(CultureInfo.InvariantCulture));
        }

        var address = parts.Count == 0 ? List.Path : List.Path + "?" + string.Join("&", parts);
        return fragment is null ? address : address + "#" + fragment;
    }

    /// <summary>
    /// "Rodyti daugiau": the same list with <see cref="VoteList.Step"/> more (at most <see cref="VoteList.Cap"/>). Null when
    /// every vote found is shown or the page holds as many as it may.
    /// </summary>
    public string? More(int shown, int total) =>
        shown >= total || shown < Shown || Shown >= VoteList.Cap
            ? null
            : (this with { Shown = Lt2.Vocabulary.ListPaging.Next(Shown, VoteList.Step, VoteList.Cap) }).Address();

    /// <summary>
    /// "Senesni balsavimai", "Ankstesni balsavimai": once the page holds <see cref="VoteList.Cap"/> and more are found, the same
    /// list from the day of the last vote shown ("Iki" set to it), from the first rows again. When all of them fall on one day, it
    /// starts from the day before, or it would show the same votes again.
    /// </summary>
    public string? Older<T>(IReadOnlyList<T> shown, Func<T, DateTimeOffset> heldAt, int total)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(heldAt);
        if (Shown < VoteList.Cap || shown.Count < VoteList.Cap || total <= shown.Count)
        {
            return null;
        }

        var first = Display.DayOf(heldAt(shown[0]));
        var last = Display.DayOf(heldAt(shown[^1]));
        return (this with { Until = last == first ? last.AddDays(-1) : last, Shown = List.First }).Address(List.ListId);
    }
}
