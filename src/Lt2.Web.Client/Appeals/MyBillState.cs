using Lt2.Api.Contracts.Appeals;

namespace Lt2.Web.Client.Appeals;

/// <summary>
/// The caller's own answers about one bill, asked once per scope and shared by the bill page's islands (taking a side,
/// the arguments, the date flag, the moderators' actions): while the server prerenders the page, one request serves them
/// all; in the browser the scope lives as long as the tab, so the answers are forgotten when another page arrives
/// (<see cref="Components.PageScope"/>) and each page reads them once. A failed answer (refused, or lost on the network or timed out: null, <see cref="Components.SharedRead"/>) is not
/// kept, so the next island asks again.
/// The person's own answer and restriction read while the server prerendered the page are carried into the page once, for all
/// its islands (<see cref="CarriedMine"/>, <see cref="CarriedRestriction"/>), so the islands starting in the browser ask nothing again.
/// After an action on the bill the island that acted calls <see cref="Announce"/>, and every other island of the page reads
/// what it shows again (<see cref="Changed"/>), in place of reloading the page; the bill's public answer read then
/// (<see cref="RecordAsync"/>) is one request for all of them.
/// </summary>
public sealed class MyBillState(IAppealsApi appeals, IModerationApi moderation, Components.PageScope page)
{
    private readonly Components.PageCache<MyBillRecordResponse> mine = new();
    private readonly Components.PageCache<BillRecordResponse> records = new();
    private readonly Components.PageCache<ModerationBillResponse> moderated = new();
    private Task<MyRestrictionResponse?>? restriction;
    private readonly HashSet<string> offered = new(StringComparer.OrdinalIgnoreCase);
    private int shownPage;

    private Dictionary<string, MyBillRecordResponse>? carriedMine;
    private MyRestrictionResponse? carriedRestriction;
    private Dictionary<string, ModerationBillResponse>? carriedModeration;
    private int carriedPage;

    /// <summary>
    /// The person's own answers on the bills the server read while it prerendered the page, carried into the page once for all
    /// its islands (registered in <c>ClientServices.AddLt2ClientComponents</c>; read again with each page that enhanced navigation
    /// brings): on the server, what was read; in the browser, set before the page's islands start, and each answer taken by the
    /// first read that asks for it (<see cref="MineAsync"/>). Not for anything else to use.
    /// </summary>
    [Microsoft.AspNetCore.Components.PersistentState(AllowUpdates = true)]
    public Dictionary<string, MyBillRecordResponse>? CarriedMine
    {
        get => mine.Answered() is { Count: > 0 } answered ? answered : null;
        set
        {
            carriedMine = value is null ? null : new Dictionary<string, MyBillRecordResponse>(value, StringComparer.OrdinalIgnoreCase);
            carriedPage = page.Number;
        }
    }

    /// <summary>The person's own writing restriction as the server read it, carried as <see cref="CarriedMine"/> is.</summary>
    [Microsoft.AspNetCore.Components.PersistentState(AllowUpdates = true)]
    public MyRestrictionResponse? CarriedRestriction
    {
        get => restriction is { IsCompletedSuccessfully: true } read ? read.Result : null;
        set
        {
            carriedRestriction = value;
            carriedPage = page.Number;
        }
    }

    /// <summary>
    /// The moderators' answer on the bill as the server read it for a moderator's page (null for everyone else), carried as
    /// <see cref="CarriedMine"/> is: the actions in the header, those beside the description and "Moderuoti" under each argument start from it.
    /// </summary>
    [Microsoft.AspNetCore.Components.PersistentState(AllowUpdates = true)]
    public Dictionary<string, ModerationBillResponse>? CarriedModeration
    {
        get => moderated.Answered() is { Count: > 0 } answered ? answered : null;
        set
        {
            carriedModeration = value is null ? null : new Dictionary<string, ModerationBillResponse>(value, StringComparer.OrdinalIgnoreCase);
            carriedPage = page.Number;
        }
    }

    /// <summary>
    /// Something on the bill changed by the caller's own action (a side taken, changed or withdrawn; the positions consent given
    /// with a first "Man svarbu"; a moderator's action):
    /// the bill's number and the island that acted, which reads its own part itself.
    /// </summary>
    public event Action<BillChange>? Changed;

    /// <summary>
    /// The positions consent was just given in one of the page's dialogs (<c>PositionConsentDialog</c>), or a press learned that it
    /// is withdrawn: every part of the page asks by it from then on, whether or not the action that followed was saved.
    /// </summary>
    public event Action<bool>? ConsentTold;

    public void TellConsent(bool given)
    {
        foreach (var (number, answer) in mine.Answered())
        {
            mine.Set(number, answer with { HasPositionConsent = given });
        }

        ConsentTold?.Invoke(given);
    }

    /// <summary>
    /// The bill's proposals were read again after the caller's own press (design 8.33): what stands beside the sides' numbers
    /// (<c>SideProposalLine</c>) shows the new answer. The bill's number and the answer.
    /// </summary>
    public event Action<string, Lt2.Api.Contracts.Parliament.BillProposalsResponse>? ProposalsRead;

    public void TellProposals(string number, Lt2.Api.Contracts.Parliament.BillProposalsResponse read) => ProposalsRead?.Invoke(number, read);

    /// <summary>
    /// The bill's proposals as the page shows them (design 8.33.7): whether any has a description, so that a text about the bill may
    /// name one. Told by their island, asked by the writing boxes (<c>MentionPick</c>), so nothing is read for it.
    /// </summary>
    public void OfferProposals(string number, bool any)
    {
        if (any)
        {
            offered.Add(number);
        }
        else
        {
            offered.Remove(number);
        }
    }

    public bool OffersProposals(string number) => offered.Contains(number);

    /// <summary>The caller wrote, changed or took back a text that names a proposal to the bill, or did: what stands under the proposals is read again.</summary>
    public event Action<string>? ProposalNamed;

    public void TellProposalNamed(string number) => ProposalNamed?.Invoke(number);

    /// <summary>The caller pressed "Parašyti argumentą" beside the side buttons: the arguments' island opens its form. The bill's number.</summary>
    public event Action<string>? WriteAsked;

    public void AskToWrite(string number) => WriteAsked?.Invoke(number);

    /// <summary>
    /// Forgets every answer about the bill and tells every other island of the page to read its part again; <paramref name="byModerator"/>:
    /// a moderator's action rather than the person's own side.
    /// </summary>
    public void Announce(string number, object from, bool byModerator = false)
    {
        Forget(number);
        moderated.Remove(number);
        carriedModeration?.Remove(number);
        restriction = null;
        carriedRestriction = null;
        Changed?.Invoke(new BillChange(number, from, byModerator));
    }

    /// <summary>The person's own side, arguments and marks on the bill (never cached anywhere else).</summary>
    public Task<MyBillRecordResponse?> MineAsync(string number)
    {
        ForgetEarlierPage();
        if (carriedMine?.Remove(number, out var carried) == true && !mine.Has(number))
        {
            mine.Set(number, carried);
        }

        return mine.GetAsync(number, async () => (await appeals.GetMineAsync(number)).Value);
    }

    /// <summary>
    /// The bill's public answer (the counts, the threshold, the arguments), read in the browser after a change; the page's
    /// own copy is the server's until then.
    /// </summary>
    public Task<BillRecordResponse?> RecordAsync(string number)
    {
        ForgetEarlierPage();
        return records.GetAsync(number, async () => (await appeals.GetRecordAsync(number)).Value);
    }

    /// <summary>The person's own writing restriction (design 8.3).</summary>
    public Task<MyRestrictionResponse?> RestrictionAsync()
    {
        ForgetEarlierPage();
        if (carriedRestriction is { } carried)
        {
            carriedRestriction = null;
            restriction ??= Task.FromResult<MyRestrictionResponse?>(carried);
        }

        if (!Components.SharedRead.Keeps(restriction))
        {
            restriction = Components.SharedRead.QuietAsync(async () => (await appeals.GetMyRestrictionAsync()).Value);
        }

        return restriction;
    }

    /// <summary>The moderators' answer for the bill; null for anyone else (the server refuses it).</summary>
    public Task<ModerationBillResponse?> ModerationAsync(string number)
    {
        ForgetEarlierPage();
        if (carriedModeration?.Remove(number, out var carried) == true && !moderated.Has(number))
        {
            moderated.Set(number, carried);
        }

        return moderated.GetAsync(number, async () => (await moderation.GetBillAsync(number)).Value);
    }

    /// <summary>Forgets the person's answer and the bill's public answer after they changed something on it.</summary>
    public void Forget(string number)
    {
        mine.Remove(number);
        records.Remove(number);
        carriedMine?.Remove(number);
    }

    private readonly Dictionary<string, NewTexts> news = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> onlyNew = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What is new on the bill to the person (design 8.11.8) changed, or "Rodyti tik neskaitytus" was switched: every island of the
    /// page showing that bill renders its marks and its filter again. The bill's number.
    /// </summary>
    public event Action<string>? NewsChanged;

    /// <summary>
    /// The texts written on the bill since the person last opened its page (design 8.11.8), as the visit's own write answered
    /// (<c>WhatsNew</c> sends it once per page, in the browser only); null before that, for a visitor and on a bill not followed.
    /// </summary>
    public NewTexts? News(string number) => news.GetValueOrDefault(number);

    /// <summary>The moment the person last opened the bill's page before this visit; what is newer is marked "Neskaityta".</summary>
    public DateTimeOffset? NewSince(string number) => News(number)?.Since;

    /// <summary>"Rodyti tik neskaitytus" is on for the bill: only on the page being read, never stored (design 8.22.1).</summary>
    public bool OnlyNew(string number) => onlyNew.Contains(number) && News(number) is { Any: true };

    /// <summary>Whether a text (an argument, a statement, a response) stands while "Rodyti tik neskaitytus" is as it is.</summary>
    public bool Keeps(string number, Guid id) => !OnlyNew(number) || News(number)!.Keeps(id);

    /// <summary>Whether a text is new to the person (a "Neskaityta" mark beside it).</summary>
    public bool IsNew(string number, Guid id) => News(number)?.IsNew(id) == true;

    /// <summary>
    /// Keeps the visit's answer (null: nothing, or forget an earlier visit's) and tells the page's islands; forgetting what was
    /// never kept tells nobody.
    /// </summary>
    public void SetNews(string number, NewTexts? answer)
    {
        if (answer is null)
        {
            var forgot = news.Remove(number);
            if (!(onlyNew.Remove(number) | forgot))
            {
                return;
            }
        }
        else
        {
            news[number] = answer;
        }

        NewsChanged?.Invoke(number);
    }

    /// <summary>"Rodyti tik neskaitytus" switched on or off by the person.</summary>
    public void ShowOnlyNew(string number, bool on)
    {
        if (on)
        {
            onlyNew.Add(number);
        }
        else
        {
            onlyNew.Remove(number);
        }

        NewsChanged?.Invoke(number);
    }

    /// <summary>
    /// The answers were read for an earlier page of the tab (enhanced navigation keeps this state, <see cref="Components.PageScope"/>):
    /// forgotten, so this page reads the person's side, arguments and marks as they are now. What is new to the reader
    /// (<see cref="SetNews"/>) is set by each page itself. What the server carried (<see cref="CarriedMine"/>) may arrive just
    /// before the page's change of address or just after it, so it is kept over one change and forgotten at the next.
    /// </summary>
    private void ForgetEarlierPage()
    {
        if (shownPage == page.Number)
        {
            return;
        }

        shownPage = page.Number;
        mine.Clear();
        records.Clear();
        moderated.Clear();
        restriction = null;
        if (page.Number > carriedPage + 1)
        {
            carriedMine = null;
            carriedRestriction = null;
            carriedModeration = null;
        }
    }
}

/// <summary>
/// A change on a bill (<see cref="MyBillState.Changed"/>): an island other than <c>From</c> showing the bill reads again.
/// <c>ByModerator</c>: a moderator's action (the moderators' actions and the organisations' statements read again); otherwise
/// the person's own side (the follow button and the date flag read again).
/// </summary>
public sealed record BillChange(string Number, object From, bool ByModerator)
{
    /// <summary>Whether the island <paramref name="island"/>, showing bill <paramref name="number"/>, should read its part again.</summary>
    public bool Concerns(string number, object island) =>
        !ReferenceEquals(From, island) && string.Equals(Number, number, StringComparison.OrdinalIgnoreCase);
}
