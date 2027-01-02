using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Mps;
using Lt2.Web.Client.Components;

namespace Lt2.Web.Client.Agenda;

/// <summary>
/// One row of "Jūsų projektai" (design 8.7): a bill the member follows that is on the agenda or was voted on in the last
/// week, with the member's own side (null: none), all from the member's own answers.
/// </summary>
public sealed record MyAgendaRow(FollowedBillResponse Bill, string? Side);

/// <summary>
/// The member's own answer for a page of the timeline: their rows by bill number, and whether they have given the positions
/// consent (design 6.5), so a row knows whether to ask for it before a first side; and whether the caller is an MP's own
/// account (design 8.5.4, owner 2026-11-17), whose rows offer no sides; and whether their consent is to an older text, so the
/// start is not shown to someone who has taken part before (design 8.28.3).
/// </summary>
public sealed record MyAgendaAnswer(IReadOnlyDictionary<string, MyBillResponse> Bills, bool HasPositionConsent, bool MpAccount = false, bool PositionConsentOutdated = false);

/// <summary>
/// The member's own answers for the front page (design 8.7), the agenda page (8.11.1, owner 2026-11-19: the same rows) and the
/// list of bills (8.12.5), asked in the browser and shared by the page's islands (the front page's panel "Jūsų projektai" and
/// start, and each row's island with its mark and side column): <c>/me/bills</c> for the bills the islands ask about and the
/// member's follows for the panel (owner, 2026-11-19: the panel has no share link; the bill's page keeps it). Each island
/// asks only for its own bill: the numbers asked in the same turn (the islands of a page start together) go in one request
/// (one per <see cref="MyBillsQuery.MaxNumbers"/>, side by side), and each bill's answer is kept, so rows added later ("Rodyti
/// daugiau") ask only for theirs. Never asked while the server prerenders, so nothing of it is in the page's HTML. A failed
/// answer (refused, or lost on the network or timed out: null, <see cref="SharedRead"/>) is not kept, so the next island asks
/// again. After a member's own action in a row the answers are read again (<see cref="RefreshAsync"/>) and
/// <see cref="Changed"/> tells every island.
/// </summary>
public sealed class MyAgendaState(IMyBillsApi bills, IFollowsApi follows, MyAccountState account, TimeProvider clock, PageScope page)
{
    /// <summary>"Voted on in the last week": the agenda's recent votes reach this far back (design 8.11.1).</summary>
    public const int RecentDays = 7;

    /// <summary>Each bill's answer for this page, by number: the request that carries it (still going, or answered).</summary>
    private readonly Dictionary<string, Task<MyAgendaAnswer?>> _asked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The numbers asked in this turn, not sent yet.</summary>
    private Gathered? _gathering;

    /// <summary>The newest answer read for this page: the consent and whether the caller is an MP's own account.</summary>
    private MyAgendaAnswer? _latest;

    private int _sent;
    private int _latestSent;
    private int _refreshed;
    private Task<IReadOnlyList<MyAgendaRow>?>? _panel;
    private int _page;

    /// <summary>
    /// What the member's own presses made of following a bill, with the last request sent before the server confirmed it: it stands over every
    /// answer to that request or an earlier one, so a read that fails after a press never turns the press back.
    /// </summary>
    private readonly Dictionary<string, (bool Following, int Sent)> _confirmed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The member's own answer changed (a side taken, changed or withdrawn): read it again.</summary>
    public event Action? Changed;

    /// <summary>The caller's own answer for one bill (its row's island); null when it failed.</summary>
    public Task<MyAgendaAnswer?> MineAsync(string number) => MineAsync([number]);

    /// <summary>
    /// The caller's own answer for the given bills, with the consent and whether the caller is an MP's own account; none (the
    /// front page's start) asks only for those, with the islands of the same turn. Null when it failed.
    /// </summary>
    public Task<MyAgendaAnswer?> MineAsync(IReadOnlyList<string> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        ForgetEarlierPage();
        var reads = new List<Task<MyAgendaAnswer?>>();
        foreach (var number in numbers)
        {
            if (!_asked.TryGetValue(number, out var read) || !SharedRead.Keeps(read))
            {
                read = Gather(number);
            }

            if (!reads.Contains(read))
            {
                reads.Add(read);
            }
        }

        if (reads.Count == 0)
        {
            if (_latest is { } latest)
            {
                return Task.FromResult<MyAgendaAnswer?>(latest with { Bills = new Dictionary<string, MyBillResponse>(StringComparer.OrdinalIgnoreCase) });
            }

            reads.Add(Gather(null));
        }

        return CombineAsync(numbers, reads);
    }

    /// <summary>
    /// Reads the caller's own answer again for every bill the page asked about, after their action in a row (the server may
    /// also have followed the bill, design 8.11.2), and tells every island. A failed read keeps the answers before it.
    /// </summary>
    public async Task RefreshAsync()
    {
        ForgetEarlierPage();
        if (_asked.Count == 0)
        {
            // The page grew in place ("Rodyti daugiau") and nothing was asked since: each row that is still there asks for its own again.
            _panel = null;
            Changed?.Invoke();
            return;
        }

        try
        {
            // Taking a side may also have followed the bill (design 8.11.2): the panel reads the follows again.
            _panel = null;
            var numbers = _asked.Keys.ToList();
            var (forPage, sent) = (_page, ++_sent);
            if (await SharedRead.QuietAsync(() => FetchAsync(numbers)) is { } fresh && forPage == _page && sent > _refreshed)
            {
                // Of two presses in different rows, the later reading stands, whichever is answered first.
                _refreshed = sent;
                var read = Task.FromResult<MyAgendaAnswer?>(fresh);
                foreach (var number in numbers)
                {
                    _asked[number] = read;
                    Answered(number, sent);
                }

                Note(fresh, sent);
            }
        }
        finally
        {
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// "Jūsų projektai" (design 8.7, owner 2026-11-17: followed only): the bills the member follows that are on the agenda
    /// (a planned date from today on) or were voted on in the last week, whichever days and rows the page shows; planned ones
    /// first by date, then by their last vote, newest first. Their own side comes from the answers the page's rows asked for,
    /// and from <c>/me/bills</c> for the others (a request per <see cref="MyBillsQuery.MaxNumbers"/> bills). Null when an
    /// answer failed.
    /// </summary>
    public Task<IReadOnlyList<MyAgendaRow>?> PanelAsync()
    {
        ForgetEarlierPage();
        if (!SharedRead.Keeps(_panel))
        {
            _panel = SharedRead.QuietAsync(PanelFetchAsync);
        }

        return _panel;
    }

    /// <summary>The followed bills the panel lists, in its order (a pure rule of the panel's scope, design 8.7).</summary>
    public static IReadOnlyList<FollowedBillResponse> OnTheAgenda(IEnumerable<FollowedBillResponse> followed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(followed);
        var since = now.AddDays(-RecentDays);
        return Ordered(followed.Where(b => b.Planned is not null || b.LastStageResult?.HeldAt >= since));
    }

    /// <summary>
    /// The panel's order (design 8.7): planned bills first by date, then the others by their last vote, newest first, and those
    /// with neither by number.
    /// </summary>
    public static IReadOnlyList<FollowedBillResponse> Ordered(IEnumerable<FollowedBillResponse> followed)
    {
        ArgumentNullException.ThrowIfNull(followed);
        var list = followed.ToList();
        return list.Where(b => b.Planned is not null).OrderBy(b => b.Planned!.Date).ThenBy(b => b.Number, StringComparer.Ordinal)
            .Concat(list.Where(b => b.Planned is null).OrderByDescending(b => b.LastStageResult?.HeldAt).ThenBy(b => b.Number, StringComparer.Ordinal))
            .ToList();
    }

    /// <summary>
    /// The panel's rows after a new read (design 8.11.2, owner 2026-12-05): a bill the member unfollowed from the panel stays in
    /// its place until the page is read again, so "Sekti" can undo a mistake; the others are the new read's. A pure rule.
    /// </summary>
    public static IReadOnlyList<MyAgendaRow> KeepUnfollowed(IReadOnlyList<MyAgendaRow> read, IReadOnlyList<MyAgendaRow>? shown, IReadOnlySet<string> unfollowed)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(unfollowed);
        if (shown is null || unfollowed.Count == 0)
        {
            return read;
        }

        var rows = read.ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            var row = shown[i];
            if (unfollowed.Contains(row.Bill.Number) && !rows.Any(r => r.Bill.Number == row.Bill.Number))
            {
                rows.Insert(Math.Min(i, rows.Count), row);
            }
        }

        return rows;
    }

    /// <summary>Bill numbers in requests of at most <see cref="MyBillsQuery.MaxNumbers"/>, none empty.</summary>
    public static IEnumerable<IReadOnlyList<string>> Requests(IReadOnlyList<string> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        for (var i = 0; i < numbers.Count; i += MyBillsQuery.MaxNumbers)
        {
            yield return numbers.Skip(i).Take(MyBillsQuery.MaxNumbers).ToList();
        }
    }

    /// <summary>
    /// The server confirmed that the member follows a bill now, or no longer does (design 8.11.2): it stands until a later read says otherwise;
    /// the panel and the rows' marks are read again, and every island told.
    /// </summary>
    public async Task FollowedAsync(string number, bool following)
    {
        ForgetEarlierPage();
        _confirmed[number] = (following, _sent);
        _panel = null;
        if (_asked.Count == 0)
        {
            Changed?.Invoke();
            return;
        }

        await RefreshAsync();
    }

    private async Task<IReadOnlyList<MyAgendaRow>?> PanelFetchAsync()
    {
        if ((await follows.GetMineAsync()).Value is not { } mine)
        {
            return null;
        }


        var listed = OnTheAgenda(mine.Bills, clock.GetUtcNow());
        if (listed.Count == 0)
        {
            return [];
        }

        // The bills the rows asked about are answered already (or on their way); only the others are asked.
        if (await MineAsync(listed.Select(b => b.Number).ToList()) is not { } own)
        {
            return null;
        }

        return listed.Select(b => new MyAgendaRow(b, own.Bills.GetValueOrDefault(b.Number)?.Side)).ToList();
    }

    /// <summary>
    /// Design 8.28.3: the new member's start is shown to a member who has never taken a side, which the answer says by the
    /// positions consent never given, or withdrawn (asked before the first side, design 6.5): one given to an older text counts
    /// as given here, though it is asked again before the next side; never to an MP's own account (8.5.4).
    /// </summary>
    public static bool ShowsStart(MyAgendaAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return !answer.HasPositionConsent && !answer.PositionConsentOutdated && !answer.MpAccount;
    }

    /// <summary>Notes the consent as given, or as missing when the server refused a side without it, and tells every row.</summary>
    public void SetConsent(bool given)
    {
        ForgetEarlierPage();
        if (_latest is null)
        {
            // Nothing read for this page yet, which grew in place: the rows ask the server, which knows.
            Changed?.Invoke();
        }
        else if (_latest is { } latest && latest.HasPositionConsent != given)
        {
            // Newer than any answer still on its way: only a request sent after this one replaces it.
            _latest = latest with { HasPositionConsent = given };
            _latestSent = _sent + 1;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// The answers were read for an earlier page of the tab (enhanced navigation keeps this state, <see cref="PageScope"/>):
    /// forgotten, so this page reads the member's sides and consent as they are now.
    /// </summary>
    private void ForgetEarlierPage()
    {
        if (_page == page.Number)
        {
            return;
        }

        _page = page.Number;
        _asked.Clear();
        _confirmed.Clear();
        _gathering = null;
        _latest = null;
        _panel = null;
    }

    /// <summary>Adds a bill (none: only the consent) to the numbers asked in this turn, and gives the request that will carry it.</summary>
    private Task<MyAgendaAnswer?> Gather(string? number)
    {
        var gathered = _gathering;
        var first = gathered is null;
        gathered ??= _gathering = new Gathered(_page);
        if (number is not null && !gathered.Numbers.Contains(number, StringComparer.OrdinalIgnoreCase))
        {
            gathered.Numbers.Add(number);
        }

        if (first)
        {
            // Started once the first number is in: the request leaves after this turn.
            gathered.Answer = SharedRead.QuietAsync(() => SendAsync(gathered));
        }

        if (number is not null)
        {
            _asked[number] = gathered.Answer;
        }

        return gathered.Answer;
    }

    private async Task<MyAgendaAnswer?> SendAsync(Gathered gathered)
    {
        // The islands that start in the same turn (a page's rows, the front page's start and panel) add their numbers first,
        // so the page asks once; the request leaves once that turn has run.
        await Task.Yield();
        if (_gathering == gathered)
        {
            _gathering = null;
        }

        var sent = ++_sent;
        var answer = await FetchAsync([.. gathered.Numbers]);
        if (answer is not null && gathered.Page == _page)
        {
            Note(answer, sent);
            gathered.Numbers.ForEach(number => Answered(number, sent));
        }

        return answer;
    }

    /// <summary>A read sent after the member's press says how it is now: the press need not be remembered.</summary>
    private void Answered(string number, int sent)
    {
        if (_confirmed.TryGetValue(number, out var own) && sent > own.Sent)
        {
            _confirmed.Remove(number);
        }
    }

    /// <summary>Keeps the consent and the MP's own account from the newest request answered, whichever ends first.</summary>
    private void Note(MyAgendaAnswer answer, int sent)
    {
        if (sent >= _latestSent)
        {
            _latest = answer;
            _latestSent = sent;
        }
    }

    /// <summary>The answers of the given bills from the requests that carry them; null when one failed.</summary>
    private async Task<MyAgendaAnswer?> CombineAsync(IReadOnlyList<string> numbers, List<Task<MyAgendaAnswer?>> reads)
    {
        var own = new Dictionary<string, MyBillResponse>(StringComparer.OrdinalIgnoreCase);
        foreach (var read in reads)
        {
            if (await read is not { } answer)
            {
                return null;
            }

            foreach (var number in numbers)
            {
                // A later read may have been answered first, and stands.
                var newest = _asked.GetValueOrDefault(number) is { IsCompletedSuccessfully: true, Result: { } later } ? later : answer;
                if (newest.Bills.TryGetValue(number, out var bill))
                {
                    own[number] = bill;
                }
            }
        }

        foreach (var number in numbers)
        {
            if (_confirmed.TryGetValue(number, out var press))
            {
                own[number] = (own.GetValueOrDefault(number) ?? new MyBillResponse(number, null, press.Following)) with { Following = press.Following };
                if (!press.Following)
                {
                    own[number] = own[number] with { New = null };
                }
            }
        }

        return _latest is { } latest ? latest with { Bills = own } : null;
    }

    private async Task<MyAgendaAnswer?> FetchAsync(List<string> numbers)
    {
        if (numbers.Count == 0)
        {
            // Nothing on the agenda to ask about: the consent and the MP's own account come from the account's own GET /me.
            return await account.MeAsync() is { } me
                ? new MyAgendaAnswer(new Dictionary<string, MyBillResponse>(StringComparer.OrdinalIgnoreCase), me.HasPositionConsent, me.Mp is { Part: PoliticianParts.Mp }, me.PositionConsentOutdated)
                : null;
        }

        // The page asks about the rows it shows (design 8.7: twenty on the front page, 8.11.1: ten a day on the agenda page;
        // 50 more a day with each "Rodyti daugiau"), within the API's limit a request, the requests side by side.
        var answers = await Task.WhenAll(Requests(numbers).Select(part => bills.GetAsync(new MyBillsQuery { Numbers = part })));
        var all = new Dictionary<string, MyBillResponse>(StringComparer.OrdinalIgnoreCase);
        foreach (var answer in answers)
        {
            if (answer.Value is not { } value)
            {
                return null;
            }

            foreach (var bill in value.Bills)
            {
                all[bill.Number] = bill;
            }
        }

        var first = answers[0].Value!;
        return new MyAgendaAnswer(all, first.HasPositionConsent, first.MpAccount, first.PositionConsentOutdated);
    }

    /// <summary>The bill numbers asked in one turn and the one request that answers them.</summary>
    private sealed class Gathered(int page)
    {
        /// <summary>The page the numbers were asked for (<see cref="PageScope.Number"/>).</summary>
        public int Page { get; } = page;

        public List<string> Numbers { get; } = [];

        public Task<MyAgendaAnswer?> Answer { get; set; } = Task.FromResult<MyAgendaAnswer?>(null);
    }
}
