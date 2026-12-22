using System.Globalization;
using Lt2.Api.Contracts.Parliament;

namespace Lt2.Web.Client.Parliament;

/// <summary>One Vilnius day of an MP's votes, newest first, each with its place in the list (1 for the first).</summary>
public sealed record MpVoteDay(DateOnly Day, IReadOnlyList<(int Number, MpVoteResponse Vote)> Rows);

/// <param name="Query">The search as used (trimmed), null when none.</param>
/// <param name="Kind">The word of the votes chosen in the address (<c>visi</c>, <c>etapai</c>, <c>priemimai</c>).</param>
/// <param name="Choice">The MP's ballot chosen, an API code (<c>BallotChoices</c>), null for every vote.</param>
/// <param name="Until">The last day shown, null for "up to the latest vote".</param>
/// <param name="Shown">How many votes to show.</param>
/// <param name="Mine">"Mano" (<c>mano=taip</c>): only votes on the bills the signed-in member follows; <paramref name="BroadInterest"/> does not count then.</param>
/// <param name="Committee">The bills' main committee (<c>komitetas=</c>, a slug the page checked), null for every committee.</param>
/// <param name="BroadInterest">
/// "Aktualūs" (<c>aktualus</c>, design 8.13.4): only votes on the bills so marked, or every vote; null while the address
/// does not say (<see cref="OpensMarked"/>).
/// </param>
public sealed record MpVoteState(string? Query, string Kind, string? Choice, DateOnly? Until, int Shown, bool Mine = false, string? Committee = null, bool? BroadInterest = null)
{
    /// <summary>The kind as the API names it.</summary>
    public string ApiKind => MpVotePaging.Kinds.First(k => k.Slug == Kind).ApiKind;

    /// <summary>Anything chosen in the form or the ballot's links (a search, a kind other than every vote, a day, a ballot).</summary>
    /// <summary>How many of the form's filters beyond the search are set ("Filtrai (n)"): the kind, the day, the committee.</summary>
    public int Active => (Kind != MpVotePaging.DefaultKind ? 1 : 0) + (Until is not null ? 1 : 0) + (Committee is not null ? 1 : 0);

    public bool Filtered => Query is not null || Kind != MpVotePaging.DefaultKind || Until is not null || Choice is not null || Committee is not null;

    /// <summary>
    /// What the list shows when the address does not say: the votes on the marked bills (owner, 2026-12-22), or every vote once
    /// there is a search or a filter, which look in all of them; the ballot is a way through the list, not a filter.
    /// </summary>
    public bool OpensMarked => Query is null && Active == 0;

    /// <summary>The state with what the list opens with said in it, for the request and the links.</summary>
    public MpVoteState Opened =>
        Mine ? this with { BroadInterest = null }
        : BroadInterest is null && OpensMarked ? this with { BroadInterest = true }
        : this;
}

/// <summary>
/// An MP's votes, <c>/p/{slug}/balsavimai</c> (design 7.3, 8.18): filtered and grown as the history of votes is. The state is
/// the page's address (<c>?q=</c>, <c>?kas=</c>, <c>?balsas=</c>, <c>?iki=</c>, <c>?rodyti=</c>); a value the page would not make
/// falls back to the default, never to an error. By day, the first <see cref="First"/>, then "Rodyti daugiau" adds
/// <see cref="Step"/> in place, up to <see cref="Cap"/> on one page; after that "Ankstesni balsavimai" starts again from the day
/// of the last vote shown.
/// </summary>
public static class MpVotePaging
{
    public const int First = 50;

    /// <summary>The votes "Rodyti daugiau" adds (owner, 2026-11-19: a list of rows, 50 a press).</summary>
    public const int Step = Lt2.Vocabulary.ListPaging.RowStep;

    /// <summary>The most one page shows (the API's <c>limit</c> at most).</summary>
    public const int Cap = MpVoteLimits.Max;

    /// <summary>Every vote: the page is the MP's whole record unless narrowed.</summary>
    public const string DefaultKind = "visi";

    /// <summary>The id of the list's sheet, where "Ankstesni balsavimai" lands.</summary>
    public const string ListId = "mp-votes";

    /// <summary>The choices of the dropdown in its order, with their words in the address and the API's kinds.</summary>
    public static IReadOnlyList<(string Slug, string ApiKind)> Kinds { get; } =
        [(DefaultKind, VoteListQuery.All), ("etapai", VoteListQuery.StageResults), ("priemimai", VoteListQuery.Adoptions)];

    /// <summary>
    /// The MP's ballots in the order of the links, with their words in the address, as the ballot list's (design 8.17); kept
    /// here, as <c>BallotList</c> needs the Lithuanian collation that only the server has.
    /// </summary>
    public static IReadOnlyList<(string Choice, string Slug)> Choices { get; } =
        [(BallotChoices.For, "uz"), (BallotChoices.Against, "pries"), (BallotChoices.Abstain, "susilaike"), (BallotChoices.DidNotVote, "nebalsavo")];

    /// <summary>The word of a ballot in the address ("uz"), null for all.</summary>
    public static string? SlugOf(string? choice) => Choices.Where(c => c.Choice == choice).Select(c => c.Slug).FirstOrDefault();

    /// <summary>The page's path for the MP.</summary>
    public static string Path(string slug) => "/p/" + Uri.EscapeDataString(slug) + "/balsavimai";

    /// <summary>The page with every vote, for the profile's "Visi balsavimai": it opens with the votes on the marked bills (design 8.18).</summary>
    public static string Whole(string slug) => Path(slug) + "?" + BroadInterestOnly.Part(false);

    /// <summary>The state from the address; anything the page would not make is the default.</summary>
    public static MpVoteState Read(string? q, string? kindSlug, string? ballot, string? until, string? show, string? mine = null, string? committee = null, string? broadInterest = null)
    {
        var kind = Kinds.Any(k => k.Slug == kindSlug) ? kindSlug! : DefaultKind;
        var choice = Choices.Where(c => c.Slug == ballot).Select(c => c.Choice).FirstOrDefault();
        return new MpVoteState(VoteListQuery.Query(q), kind, choice, VoteListQuery.Until(until), Shown(show), mine == MineOnly.Value, string.IsNullOrWhiteSpace(committee) ? null : committee.Trim(),
            BroadInterestOnly.Read(broadInterest));
    }

    /// <summary>How many the page shows: <c>rodyti</c> when it is a whole number from <see cref="First"/> to <see cref="Cap"/>.</summary>
    public static int Shown(string? show) =>
        int.TryParse(show, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= First && n <= Cap ? n : First;

    /// <summary>The page's address with this state, landing on <paramref name="fragment"/>; defaults are left out.</summary>
    public static string Address(string slug, MpVoteState state, string? fragment = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var parts = new List<string>();
        if (state.Query is { } q)
        {
            parts.Add("q=" + Uri.EscapeDataString(q));
        }

        if (state.Kind != DefaultKind)
        {
            parts.Add("kas=" + state.Kind);
        }

        if (SlugOf(state.Choice) is { } ballot)
        {
            parts.Add("balsas=" + ballot);
        }

        if (state.Until is { } until)
        {
            parts.Add("iki=" + Display.Day(until));
        }

        if (state.Committee is { } committee)
        {
            parts.Add("komitetas=" + Uri.EscapeDataString(committee));
        }

        if (state.Mine)
        {
            parts.Add(MineOnly.Parameter + "=" + MineOnly.Value);
        }
        else if (state.BroadInterest is { } marked && marked != state.OpensMarked)
        {
            parts.Add(BroadInterestOnly.Part(marked));
        }

        if (state.Shown != First)
        {
            parts.Add("rodyti=" + state.Shown.ToString(CultureInfo.InvariantCulture));
        }

        var path = Path(slug);
        var address = parts.Count == 0 ? path : path + "?" + string.Join("&", parts);
        return fragment is null ? address : address + "#" + fragment;
    }

    /// <summary>
    /// "Rodyti daugiau": the same list with <see cref="Step"/> more (at most <see cref="Cap"/>). Null when every vote found is
    /// shown or the page holds as many as it may.
    /// </summary>
    public static string? More(string slug, MpVoteState state, int shown, int total)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (shown >= total || shown < state.Shown || state.Shown >= Cap)
        {
            return null;
        }

        return Address(slug, state with { Shown = Lt2.Vocabulary.ListPaging.Next(state.Shown, Step, Cap) });
    }

    /// <summary>
    /// "Ankstesni balsavimai": once the page holds <see cref="Cap"/> and more are found, the same filters from the day of the
    /// last vote shown ("Iki" set to it), from the first <see cref="First"/> again. When all of them fall on one day, it starts
    /// from the day before, or it would show the same votes again.
    /// </summary>
    public static string? Older(string slug, MpVoteState state, IReadOnlyList<MpVoteResponse> shown, int total)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(shown);
        if (state.Shown < Cap || shown.Count < Cap || total <= shown.Count)
        {
            return null;
        }

        var first = Display.DayOf(shown[0].Vote.HeldAt);
        var last = Display.DayOf(shown[^1].Vote.HeldAt);
        return Address(slug, state with { Until = last == first ? last.AddDays(-1) : last, Shown = First }, ListId);
    }

    /// <summary>The id of the <paramref name="number"/>-th row.</summary>
    public static string Row(int number) => "vote-" + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The votes by Vilnius day, newest day first, each day once (the votes come newest first).</summary>
    public static IReadOnlyList<MpVoteDay> Days(IReadOnlyList<MpVoteResponse> votes)
    {
        ArgumentNullException.ThrowIfNull(votes);
        return votes
            .Select((v, i) => (Number: i + 1, Vote: v))
            .GroupBy(r => Display.DayOf(r.Vote.Vote.HeldAt))
            .Select(g => new MpVoteDay(g.Key, g.ToList()))
            .ToList();
    }
}
