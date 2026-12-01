namespace Lt2.Api.Contracts.Pledges;

/// <summary>
/// One stretch of a pledge campaign's bar (design 8.29.3): from the sum before it (or 0) up to <see cref="To"/>, a milestone or
/// the goal. <see cref="Width"/> is its share of the bar in whole percent; <see cref="Received"/> and <see cref="Pledged"/> are
/// how much of it each part fills, in tenths of a percent of the stretch (together at most 1 000). <see cref="Current"/>: the
/// stretch the total has reached into, drawn widest.
/// </summary>
public sealed record PledgeBarStretch(int To, string? Text, bool IsGoal, int Width, int Received, int Pledged, bool Current);

/// <summary>
/// The bar in stretches, milestone to milestone (design 8.29.3), not to scale: the stretch the total is in takes most of the
/// bar (<see cref="CurrentShare"/>), the ones before it share 15 % evenly and so do the ones after (85 % when only one side has any), so the next step reads clearly even
/// when the last one lies far beyond. Each stretch ends at a mark labelled with its sum above and its name below. A pure
/// function, shared by the page and the administrators' island.
/// </summary>
public static class PledgeBarLayout
{
    /// <summary>The current stretch's share of the bar, in percent, when others stand before or after it.</summary>
    public const int CurrentShare = 70;

    public static IReadOnlyList<PledgeBarStretch> Stretches(int goal, IEnumerable<(int Amount, string Text)> milestones, long received, long pledged)
    {
        var steps = milestones.Where(m => m.Amount > 0).GroupBy(m => m.Amount).Select(g => (Amount: g.Key, Text: (string?)g.First().Text)).ToList();
        if (goal > 0 && steps.All(s => s.Amount != goal))
        {
            steps.Add((goal, null));
        }

        steps.Sort((a, b) => a.Amount.CompareTo(b.Amount));
        if (steps.Count == 0)
        {
            return [];
        }

        received = Math.Max(0, received);
        var total = received + Math.Max(0, pledged);
        var current = steps.FindIndex(s => total < s.Amount);
        if (current < 0)
        {
            current = steps.Count - 1;
        }

        var before = current;
        var after = steps.Count - 1 - current;
        var sides = (before > 0 ? 1 : 0) + (after > 0 ? 1 : 0);
        var currentWidth = sides switch { 0 => 100, 1 => 100 - (100 - CurrentShare) / 2, _ => CurrentShare };
        var sideShare = sides == 0 ? 0 : (100 - currentWidth) / sides;
        var widths = new int[steps.Count];
        Spread(widths, 0, before, sideShare);
        Spread(widths, current + 1, after, sideShare);
        widths[current] = 100 - widths.Sum();

        var stretches = new List<PledgeBarStretch>(steps.Count);
        long from = 0;
        for (var i = 0; i < steps.Count; i++)
        {
            var (to, text) = steps[i];
            var span = to - from;
            var r = Fill(received, from, span);
            var both = Fill(total, from, span);
            stretches.Add(new PledgeBarStretch(to, text, to == goal, widths[i], r, both - r, i == current));
            from = to;
        }

        return stretches;
    }

    /// <summary>Shares <paramref name="share"/> percent among <paramref name="count"/> stretches from <paramref name="start"/>, the first ones taking what does not divide.</summary>
    private static void Spread(int[] widths, int start, int count, int share)
    {
        for (var i = 0; i < count; i++)
        {
            widths[start + i] = share / count + (i < share % count ? 1 : 0);
        }
    }

    /// <summary>How much of a stretch of <paramref name="span"/> from <paramref name="from"/> a sum fills, in tenths of a percent.</summary>
    private static int Fill(long sum, long from, long span) =>
        span <= 0 ? 0 : (int)(Math.Clamp(sum - from, 0, span) * 1000 / span);
}
