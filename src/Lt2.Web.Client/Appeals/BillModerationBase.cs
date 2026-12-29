using Lt2.Api.Contracts.Appeals;
using Lt2.Vocabulary;
using Lt2.Web.Client.Components;
using Microsoft.AspNetCore.Components;

namespace Lt2.Web.Client.Appeals;

/// <summary>
/// The moderators' two islands on a bill's page (design 8.12.3; owner, 2026-12-29: no section of their own): "Moderuoti" in the
/// header (<c>BillModeration</c>) and the actions beside the description (<c>DescriptionModeration</c>), rendered only when the
/// server found a moderator or an administrator in a staff-passkey session. Both start from one moderators-only answer, read once
/// while the server prerenders and carried into the page (<see cref="MyBillState.CarriedModeration"/>); for anyone else the server
/// refuses it and nothing renders. After an action the island tells the page's others, reads the answer again, and the server's
/// part of the page is read again in place (no reload), so it all shows the result.
/// </summary>
public abstract class BillModerationBase : InteractiveBase<AppealUi>, IDisposable
{
    private string? _shown;

    [Inject] private MyBillState Mine { get; set; } = default!;

    [Inject] private NavigationManager Navigation { get; set; } = default!;

    [Parameter, EditorRequired] public string Number { get; set; } = "";

    /// <summary>The bill's text on e-seimas, one press away in the description's form (design 8.11.4, 8.12.3).</summary>
    [Parameter] public string? ESeimasUrl { get; set; }

    /// <summary>The answer for a bill whose record is open or closed, or a finished one without a record; null shows nothing (a hidden record, 8.3).</summary>
    protected ModerationBillResponse? Shown { get; private set; }

    protected override async Task OnParametersSetAsync()
    {
        if (string.Equals(_shown, Number, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var first = _shown is null;
        _shown = Number;
        Shown = null;
        if (await IsSignedInAsync())
        {
            await ReadAsync();
        }

        // In the browser: an action elsewhere on the page (an argument's "Moderuoti", the other island) shows here too.
        if (first && RendererInfo.IsInteractive)
        {
            Mine.Changed += OnChanged;
        }
    }

    public void Dispose()
    {
        Mine.Changed -= OnChanged;
        GC.SuppressFinalize(this);
    }

    /// <summary>Reads what the island shows; an answer that did not come leaves what it had.</summary>
    protected virtual async Task ReadAsync()
    {
        var read = await StartReadOrNullAsync(() => Mine.ModerationAsync(Number));
        Shown = (read ?? Shown) is { Status: BillRecordStatuses.Open or BillRecordStatuses.Closed } state ? state : null;
    }

    /// <summary>After this island's own action.</summary>
    protected async Task ActedAsync(string _)
    {
        Mine.Announce(Number, this, byModerator: true);
        await ReadAsync();
        Navigation.Refresh();
    }

    private void OnChanged(BillChange change)
    {
        if (!change.ByModerator || !change.Concerns(Number, this))
        {
            return;
        }

        _ = InvokeAsync(async () =>
        {
            await ReadAsync();
            StateHasChanged();
        });
    }
}
