namespace Lt2.Web.Client.Appeals;

/// <summary>
/// One change of the member's side on a bill at a time, for every pair of side buttons on the page (design 8.12.1): a bill's page
/// has two, and a list can show a bill twice. A pair that sends takes the bill here first and lets it go once the answers are read
/// again; meanwhile the other pairs of the same bill are disabled and look busy too, so an opposite press cannot overtake the
/// first request and leave the older choice standing.
/// </summary>
public sealed class SideWrites
{
    private readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A change on the bill with this number began or ended.</summary>
    public event Action<string>? Changed;

    public bool Running(string number) => _running.Contains(number);

    /// <summary>Runs <paramref name="change"/> unless another change on the bill is running; false when it did not run.</summary>
    public async Task<bool> RunAsync(string number, Func<Task> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!_running.Add(number))
        {
            return false;
        }

        try
        {
            Changed?.Invoke(number);
            await change();
            return true;
        }
        finally
        {
            _running.Remove(number);
            Changed?.Invoke(number);
        }
    }
}
