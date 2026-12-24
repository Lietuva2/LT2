using Lt2.SharedKernel;

namespace Lt2.Identity.Domain;

/// <summary>Pledges and their campaign (design 8.30) as pure functions: the limits, the state and how a pledge counts.</summary>
internal static class PledgeRules
{
    public const int TitleMaxLength = 120;
    public const int TextMaxLength = 4000;
    public const int GoalMax = 1_000_000;
    public const int AmountMax = 10_000;
    public const int MonthsMax = 24;
    public const int MilestonesMax = 5;
    public const int MilestoneTextMaxLength = 120;

    /// <summary>The estimate's lines, and its texts' lengths (design 8.30.1).</summary>
    public const int CostsMax = 40;
    public const int CostNameMaxLength = 120;
    public const int CostNoteMaxLength = 300;
    public const int EstimateTitleMaxLength = 120;
    public const int EstimateNoteMaxLength = 600;

    /// <summary>An administrator's description of an entry of "Gauta be pažado".</summary>
    public const int ReceivedNoteMax = 200;

    /// <summary>A payment code: <see cref="ReferencePrefix"/> and four characters that cannot be mistaken for one another.</summary>
    public const string ReferencePrefix = PledgeReferences.Prefix;
    public const int ReferenceLength = PledgeReferences.Length;

    /// <summary>A new random payment code.</summary>
    public static string NewReference() =>
        ReferencePrefix + string.Create(4, 0, (chars, _) =>
        {
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = PledgeReferences.Alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(PledgeReferences.Alphabet.Length)];
            }
        });

    /// <summary>A payment code as an administrator typed it (<see cref="PledgeReferences.Read"/>), or null when it cannot be one.</summary>
    public static string? ReadReference(string? typed) => PledgeReferences.Read(typed);

    /// <summary>After a reached close, a one-time pledge's address is kept at most this many days for reminders.</summary>
    public const int KeptDaysAfterClose = 90;

    /// <summary>A monthly pledge's address is kept until its last month has passed, and this many days more.</summary>
    public const int KeptDaysAfterLastMonth = 30;

    /// <summary>One pledge gets at most one reminder in this time.</summary>
    public static readonly TimeSpan RemindEvery = TimeSpan.FromDays(14);

    /// <summary>
    /// The last day a pledge's address is kept after a reached campaign closed on <paramref name="closedOn"/> (design 8.30.1):
    /// a one-time pledge 90 days; a monthly one until its months have passed, plus 30 days.
    /// </summary>
    public static DateOnly KeepUntil(DateOnly closedOn, string kind, int months) =>
        kind == PledgeKinds.Monthly ? closedOn.AddMonths(Math.Max(1, months)).AddDays(KeptDaysAfterLastMonth) : closedOn.AddDays(KeptDaysAfterClose);

    /// <summary>Whether a pledge may be reminded now: something is still to come, and no reminder went in the last <see cref="RemindEvery"/>.</summary>
    public static bool MayRemind(long outstanding, DateTimeOffset? remindedAt, DateTimeOffset now) =>
        outstanding > 0 && (remindedAt is null || now - remindedAt.Value >= RemindEvery);

    /// <summary>
    /// Whether a monthly email is due for a pledge (design 8.30.4): a monthly pledge with something still to come, whose last
    /// email (the pay link, a send or the previous monthly one) went a calendar month ago or more.
    /// </summary>
    public static bool MonthlyDue(string kind, long outstanding, DateTimeOffset? lastSent, DateTimeOffset now) =>
        kind == PledgeKinds.Monthly && outstanding > 0 && lastSent is { } last && last.AddMonths(1) <= now;

    /// <summary>
    /// Whether a campaign's goal is reached for sending the pay link (design 8.30.1): what came in and what the
    /// pledges still promise together make the goal.
    /// </summary>
    public static bool GoalReached(long receivedTotal, long outstanding, int goal) => receivedTotal + outstanding >= goal;

    /// <summary>What of a pledge is still to come: what it counts towards the goal less what was paid against it, never below 0.</summary>
    public static long Outstanding(int amount, string kind, int months, int paid) => Math.Max(0, Counted(amount, kind, months) - Math.Max(0, paid));

    /// <summary>A pending visitor's request is deleted a day after it was made (design 8.30.2).</summary>
    public static readonly TimeSpan RequestKept = TimeSpan.FromDays(1);

    /// <summary>
    /// What a pledge adds towards the goal (design 8.30.2): a one-time pledge its amount, a monthly one its amount times its
    /// months.
    /// </summary>
    public static long Counted(int amount, string kind, int months) => PledgeKinds.Counted(amount, kind, months);

    /// <summary>The months as stored: those given for a monthly pledge, 1 for a one-time one.</summary>
    public static int MonthsOf(string kind, int? months) => kind == PledgeKinds.Monthly ? months ?? 0 : 1;

    /// <summary>The refusal of a pledge's amount, kind and months, or null when they hold.</summary>
    public static string? CheckPledge(int amount, string? kind, int? months)
    {
        if (amount is < 1 or > AmountMax)
        {
            return "pledge.amount";
        }

        if (kind is null || !PledgeKinds.All.Contains(kind))
        {
            return "pledge.kind";
        }

        return kind == PledgeKinds.Monthly && months is not (>= 1 and <= MonthsMax) ? "pledge.months" : null;
    }

    /// <summary>
    /// The refusal of a campaign's title, text, goal, last day (none, or today or later), or null when they hold (design 8.30.1).
    /// </summary>
    public static (string Code, string Field)? CheckCampaign(string? title, string? text, int goal, DateOnly? lastDay, DateOnly today)
    {
        var t = (title ?? "").Trim();
        if (t.Length == 0 || t.Length > TitleMaxLength)
        {
            return ("pledge.campaign-title", "title");
        }

        var body = (text ?? "").Trim();
        if (body.Length == 0 || body.Length > TextMaxLength)
        {
            return ("pledge.campaign-text", "text");
        }

        if (goal is < 1 or > GoalMax)
        {
            return ("pledge.campaign-goal", "goal");
        }

        return lastDay < today ? ("pledge.campaign-last-day", "lastDay") : null;
    }

    /// <summary>
    /// The refusal of a campaign's milestones, or null when they hold (design 8.30.1): at most <see cref="MilestonesMax"/>, each a
    /// sum from 1 to <see cref="GoalMax"/> with a text of up to <see cref="MilestoneTextMaxLength"/> characters, no two at one sum.
    /// </summary>
    public static string? CheckMilestones(IReadOnlyList<(int Amount, string? Text)>? milestones)
    {
        if (milestones is null || milestones.Count == 0)
        {
            return null;
        }

        if (milestones.Count > MilestonesMax)
        {
            return "pledge.milestones";
        }

        foreach (var (amount, text) in milestones)
        {
            var t = (text ?? "").Trim();
            if (amount is < 1 or > GoalMax || t.Length == 0 || t.Length > MilestoneTextMaxLength)
            {
                return "pledge.milestones";
            }
        }

        return milestones.Select(m => m.Amount).Distinct().Count() == milestones.Count ? null : "pledge.milestones";
    }

    /// <summary>
    /// The refusal of a campaign's estimate, or null when it holds (design 8.30.1): a title and a note within their lengths, both
    /// optional; at most <see cref="CostsMax"/> costs, each with a name, an optional explanation, a sum from 1 to
    /// <see cref="GoalMax"/>, for a monthly one its months, 1 to <see cref="MonthsMax"/>, and optionally the milestone it belongs
    /// to, one of <paramref name="milestones"/> by its sum.
    /// </summary>
    public static (string Code, string Field)? CheckEstimate(
        string? title, string? note, IReadOnlyList<PledgeCostLine>? costs, IEnumerable<int> milestones)
    {
        if ((title ?? "").Trim().Length > EstimateTitleMaxLength)
        {
            return ("pledge.estimate-title", "estimateTitle");
        }

        if ((note ?? "").Trim().Length > EstimateNoteMaxLength)
        {
            return ("pledge.estimate-note", "estimateNote");
        }

        var lines = costs ?? [];
        if (lines.Count > CostsMax || !lines.All(IsCost))
        {
            return ("pledge.costs", "costs");
        }

        return lines.Select(c => c.Milestone).OfType<int>().Except(milestones).Any() ? ("pledge.cost-milestone", "costs") : null;
    }

    private static bool IsCost(PledgeCostLine cost) =>
        (cost.Name ?? "").Trim().Length is >= 1 and <= CostNameMaxLength
        && (cost.Note ?? "").Trim().Length <= CostNoteMaxLength
        && cost.Amount is >= 1 and <= GoalMax
        && PledgeKinds.All.Contains(cost.Kind)
        && (cost.Kind != PledgeKinds.Monthly || cost.Months is >= 1 and <= MonthsMax);

    /// <summary>The sum the whole bar stands for: the goal, or the highest milestone when one lies beyond it.</summary>
    public static int Scale(int goal, IEnumerable<int> milestones) => Math.Max(goal, milestones.DefaultIfEmpty(0).Max());

    /// <summary>Where a sum sits on the bar, in whole percent of its <paramref name="scale"/> (at most 100).</summary>
    public static int Mark(int amount, int scale) => scale <= 0 ? 0 : (int)Math.Min(100, Math.Max(0, (long)amount) * 100 / scale);

    /// <summary>
    /// Where a campaign is on <paramref name="today"/> (Vilnius): closed once it has an outcome; open through its last day, or
    /// until it is closed when it has none; awaiting its outcome after its last day.
    /// </summary>
    public static string State(DateTimeOffset? closedAt, DateOnly? lastDay, DateOnly today) =>
        closedAt is not null ? CampaignStates.Closed : lastDay is null || today <= lastDay ? CampaignStates.Open : CampaignStates.Awaiting;

    /// <summary>
    /// Owner, 2026-12-14 (design 8.30.2): whether the campaign's pledges may be withdrawn: while it is not closed (open or awaiting
    /// its outcome) and after it closed reached, until each is paid in full (then its address is gone and nothing finds it); not
    /// after it closed unreached, when the pledges are gone already.
    /// </summary>
    public static bool MayWithdraw(DateTimeOffset? closedAt, string? outcome) =>
        closedAt is null || outcome == CampaignOutcomes.Reached;

    /// <summary>
    /// The bar's two parts in whole percent of its scale, the goal or the highest milestone (design 8.30.3): what was received, then what is pledged after it; together
    /// at most 100, the received part first (the sums themselves may pass the goal).
    /// </summary>
    public static (int Received, int Pledged) Bar(long received, long pledged, int scale)
    {
        if (scale <= 0)
        {
            return (0, 0);
        }

        var r = (int)Math.Min(100, Math.Max(0, received) * 100 / scale);
        var both = (int)Math.Min(100, (Math.Max(0, received) + Math.Max(0, pledged)) * 100 / scale);
        return (r, both - r);
    }
}
