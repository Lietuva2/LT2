using Lt2.Web.Client.Components;
using Microsoft.AspNetCore.Components;

namespace Lt2.Web.Client.Appeals;

/// <summary>
/// What a moderator's actions on one item have in common (<c>ModerationActions</c>, <c>CommentModerationActions</c>,
/// <c>OrgModerationActions</c>; design 8.3): the action whose form is open in place of the <see cref="ModerationMenu"/>, the
/// statement typed, the confirmation that stays after the action closes, whether the caller is an administrator (who also
/// gets "Užrakinti autoriaus paskyrą"), and how each kind of action ends: the moderators' tabs are told (<see cref="QueueChanges"/>)
/// after every one; the host is told after an action on the item and after restricting its author, not after locking the
/// author's account (the item itself is as it was).
/// </summary>
public abstract class ModerationHostBase : InteractiveBase<AppealUi>
{
    /// <summary>The moderators' tabs, told after an action so their counts are read again (design 8.3); null elsewhere.</summary>
    [CascadingParameter] public QueueChanges? QueueChanges { get; set; }

    [Inject] private MyAccountState Account { get; set; } = default!;

    /// <summary>The action whose form is open; null while the menu shows.</summary>
    protected string? OpenAction { get; set; }

    /// <summary>The confirmation of the last action, shown after its form closes.</summary>
    protected string? Done { get; set; }

    /// <summary>An action that ends the item's moderation went through: the menu is not shown again.</summary>
    protected bool Finished { get; set; }

    /// <summary>The statement (or note) typed in the open form.</summary>
    protected string StatementText { get; set; } = "";

    /// <summary>The caller holds the administrator's role in this session (asked once per page, never while prerendering).</summary>
    protected bool Administrator { get; private set; }

    protected override async Task OnInitializedAsync() => Administrator = await Account.IsAdministratorAsync(RendererInfo.IsInteractive);

    /// <summary>Closes the open form.</summary>
    protected void Close() => OpenAction = null;

    /// <summary>The author's writing was restricted: the confirmation, the host told, then the tabs.</summary>
    protected async Task RestrictedAsync(Func<Task> tellHost)
    {
        ArgumentNullException.ThrowIfNull(tellHost);
        OpenAction = null;
        Done = L["Restrict.Done"];
        await tellHost();
        await QueueChangedAsync();
    }

    /// <summary>The author's account was locked: the confirmation and the tabs; the item is as it was, so the host is not told.</summary>
    protected async Task LockedAsync()
    {
        OpenAction = null;
        Done = L["Lock.Done"];
        await QueueChangedAsync();
    }

    /// <summary>An action on the item went through: its confirmation, the host told, then the tabs.</summary>
    protected async Task ActedAsync(string done, bool finishes, Func<Task> tellHost)
    {
        ArgumentNullException.ThrowIfNull(tellHost);
        OpenAction = null;
        Finished = finishes;
        Done = done;
        await tellHost();
        await QueueChangedAsync();
    }

    private Task QueueChangedAsync() => QueueChanges?.ChangedAsync() ?? Task.CompletedTask;
}
