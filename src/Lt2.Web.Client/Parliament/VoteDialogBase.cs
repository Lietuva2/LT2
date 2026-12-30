using Lt2.Web.Client.Appeals;
using Lt2.Web.Client.Components;
using Microsoft.AspNetCore.Components;

namespace Lt2.Web.Client.Parliament;

/// <summary>
/// A moderator's form in a dialog on a vote's page (<c>VoteClassificationDialog</c>, <c>DebateDialog</c>; design 7.2, 8.29.4), opened from
/// "Moderuoti" (<c>VoteModeration</c>), which renders it while it is open. Closed with something typed, or taken away with the page,
/// it keeps the text for the tab (<see cref="ModerationDrafts"/>), as a bill's form does (8.12.3), and starts from it when opened again.
/// </summary>
/// <typeparam name="TDraft">What the form holds; compared by value.</typeparam>
public abstract class VoteDialogBase<TDraft> : InteractiveBase<AppealUi>, IDisposable
    where TDraft : class
{
    private TDraft? _start;

    [Inject] private ModerationDrafts Drafts { get; set; } = default!;

    [Parameter, EditorRequired] public long VoteId { get; set; }

    /// <summary>The action whose form this is, as "Moderuoti" names it.</summary>
    [Parameter, EditorRequired] public string Action { get; set; } = "";

    /// <summary>The action went through and the dialog is shut: the confirmation to show.</summary>
    [Parameter, EditorRequired] public EventCallback<string> OnDone { get; set; }

    /// <summary>The moderator closed the dialog without sending.</summary>
    [Parameter, EditorRequired] public EventCallback OnClose { get; set; }

    protected ModalDialog? Dialog { get; set; }

    /// <summary>What the form holds now.</summary>
    protected abstract TDraft Written();

    /// <summary>Puts back what was typed before.</summary>
    protected abstract void Restore(TDraft kept);

    private bool Typed => _start is not null && !Written().Equals(_start);

    /// <summary>The name a vote's kept forms go by, beside the bills' numbers.</summary>
    public static string DraftsOf(long voteId) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"vote {voteId}");

    /// <summary>The fields hold what the action starts from: anything else in them is typed. A text kept earlier is put back.</summary>
    protected void Started()
    {
        _start = Written();
        if (Drafts.Of<TDraft>(DraftsOf(VoteId), Action) is { } kept)
        {
            Restore(kept);
            Drafts.Drop(DraftsOf(VoteId), Action);
        }
    }

    protected Task CloseAsync() => Dialog!.CancelAsync();

    /// <summary>The dialog is shut: what was typed is kept before the host shows what it keeps.</summary>
    protected Task ClosedAsync()
    {
        KeepTyped();
        return OnClose.InvokeAsync();
    }

    /// <summary>Sent: nothing is kept, and the dialog is shut before the host takes it away, so the focus goes back.</summary>
    protected async Task DoneAsync(string done)
    {
        _start = null;
        if (Dialog is not null)
        {
            await Dialog.ShutAsync();
        }

        await OnDone.InvokeAsync(done);
    }

    protected override void OnAfterRender(bool firstRender)
    {
        base.OnAfterRender(firstRender);
        Drafts.Editing(this, Typed);
    }

    /// <summary>The page went away with the form open (a phone's "back").</summary>
    public void Dispose()
    {
        KeepTyped();
        Drafts.Editing(this, false);
        GC.SuppressFinalize(this);
    }

    private void KeepTyped()
    {
        if (Typed)
        {
            Drafts.Keep(DraftsOf(VoteId), Action, Written());
            _start = null;
        }
    }
}
