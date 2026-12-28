using Lt2.SharedKernel;

namespace Lt2.Notifications.Digests;

/// <summary>
/// When summaries are made and what goes in them (design 8.4), as pure functions. Times are Vilnius local times.
/// </summary>
internal static class DigestRules
{
    public const string Weekly = DigestKinds.Weekly;
    public const string BeforeVote = DigestKinds.BeforeVote;
    public const string BeforeCommittee = DigestKinds.BeforeCommittee;
    public const string Urgent = DigestKinds.Urgent;

    /// <summary>How far ahead the next summary is looked for: the sittings the agenda knows (about 10–12 days) and a little more.</summary>
    public const int SittingsKnownDays = 21;

    public static DateOnly WeekStart(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    /// <summary>Monday to Friday. Public holidays are not known to the system yet, so they count as working days.</summary>
    public static bool IsWorkingDay(DateOnly day) => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    public static DateOnly WorkingDayBefore(DateOnly day)
    {
        var d = day.AddDays(-1);
        while (!IsWorkingDay(d))
        {
            d = d.AddDays(-1);
        }

        return d;
    }

    /// <summary>A time setting: "HH:mm", or "off".</summary>
    public static TimeOnly? TimeOf(string setting) =>
        TimeOnly.TryParseExact(setting, "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ? t : null;

    /// <summary>The arguments per side a summary holds (design 8.4): the most endorsed.</summary>
    public const int ReasonsPerSide = 2;

    /// <summary>The Monday whose weekly summary is the next to go: today if it is Monday, otherwise the coming one.</summary>
    public static DateOnly WeeklySendingDay(DateOnly today) => today.AddDays((8 - (int)today.DayOfWeek) % 7);

    /// <summary>A Vilnius day at a Vilnius time, as a moment.</summary>
    public static DateTimeOffset At(DateOnly day, TimeOnly time) => FromVilnius(day.ToDateTime(time));

    /// <summary>A Vilnius wall-clock time as a moment; one the clocks skip in spring is read an hour later.</summary>
    private static DateTimeOffset FromVilnius(DateTime local)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (VilniusTime.Zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, VilniusTime.Zone), TimeSpan.Zero);
    }

    /// <summary>
    /// When a summary that goes at <paramref name="sendAt"/> is prepared (design 8.19.2, owner 2026-11-17):
    /// <paramref name="reviewHours"/> earlier on the Vilnius clock, so Monday 07:00 is prepared on Sunday 07:00 whatever the
    /// clocks did that night.
    /// </summary>
    public static DateTimeOffset PreparedAt(DateTimeOffset sendAt, int reviewHours) =>
        FromVilnius(TimeZoneInfo.ConvertTime(sendAt, VilniusTime.Zone).DateTime.AddHours(-reviewHours));

    /// <summary>
    /// A weekly, before-vote or before-committee summary is decided once, by the first pass at or after its preparation time, until its sending
    /// day ends in Vilnius (design 8.19.2): <see cref="OnPreparation"/> then prepares it or records it dropped, and either counts
    /// as made. One first found after its sending time (the worker was down) is decided then, and if prepared goes in the same pass.
    /// </summary>
    public static bool PreparationDue(DateTimeOffset now, DateTimeOffset sendAt, int reviewHours, bool alreadyMade) =>
        !alreadyMade && now >= PreparedAt(sendAt, reviewHours) && VilniusTime.DateOf(now) <= VilniusTime.DateOf(sendAt);

    /// <summary>
    /// What the deciding pass does with a summary (design 8.19.2, owner 2026-12-14): with a qualifying bill it is prepared;
    /// with none it is recorded dropped, so it is not prepared later that day when a bill qualifies after the preparation
    /// time (such a bill waits for the next summary, and nothing goes unreviewed).
    /// </summary>
    public static DigestPreparation OnPreparation(int qualifying) => qualifying > 0 ? DigestPreparation.Prepare : DigestPreparation.Drop;

    /// <summary>A prepared summary goes once its time has come; nobody approves it (owner, 2026-11-17).</summary>
    public static bool SendingDue(DateTimeOffset now, DateTimeOffset? dueAt) => dueAt is not { } at || now >= at;

    /// <summary>
    /// A prepared summary goes on its sending day only (design 8.19.2): once that Vilnius day is over (the worker was down) it
    /// does not go and is dropped. One with no sending time never misses it.
    /// </summary>
    public static bool SendingDayPassed(DateTimeOffset now, DateTimeOffset? dueAt) =>
        dueAt is { } at && VilniusTime.DateOf(now) > VilniusTime.DateOf(at);

    /// <summary>
    /// Whether a before-vote summary's bill is still planned for its sitting at a voted stage when the summary goes (design
    /// 8.19.2): one moved or taken off the agenda drops out, as <see cref="BeforeVoteItems"/> would not have chosen it.
    /// </summary>
    public static bool StillOnSitting(DigestCandidate candidate, DateOnly sitting) => VotedOn(candidate, sitting) is not null;

    /// <summary>
    /// The bill's planned day at that sitting when it is voted on there, whichever of its days it is: a bill considered on Tuesday
    /// and adopted on Thursday is voted on at both.
    /// </summary>
    private static PlannedDate? VotedOn(DigestCandidate candidate, DateOnly sitting) =>
        candidate.PlannedDays.FirstOrDefault(p => p.Date == sitting && p.Stage is not null);

    /// <summary>
    /// The planned day and stage a summary gives for a bill: a before-vote summary's is its own <paramref name="sitting"/>'s, any
    /// other's the bill's first.
    /// </summary>
    public static PlannedDate? DayOf(string kind, DateOnly? sitting, DigestCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return kind == BeforeVote && sitting is { } vote ? VotedOn(candidate, vote) : candidate.Planned;
    }

    private static bool PlannedInWeek(DigestCandidate c, DateOnly weekStart) => c.PlannedDays.Any(p => WeekStart(p.Date) == weekStart);

    /// <summary>A record enters summaries when it reached its own threshold and its sending is not held.</summary>
    public static bool Eligible(DigestCandidate candidate) => candidate.ReachedThreshold && !candidate.Held;

    /// <summary>
    /// "Changed notably since the last summary" (design 8.4, decided 2026-11-13): the record was never in a summary, or its
    /// participants (both sides) changed by at least <paramref name="notableShare"/> (setting
    /// <c>Digest:NotableChange</c>) since the last summary that held it.
    /// </summary>
    public static bool ChangedNotably(int participantsNow, int? participantsAtLastSummary, decimal notableShare) =>
        participantsAtLastSummary is not { } last
        || (last == 0 ? participantsNow > 0 : Math.Abs(participantsNow - last) >= notableShare * last);

    /// <summary>
    /// The weekly summary lists eligible records on that week's agenda, changed notably since their last summary, or (design
    /// 8.32.5) with a committee day that week as the main committee (<paramref name="inCommittee"/>, by bill number).
    /// </summary>
    public static IReadOnlyList<DigestCandidate> WeeklyItems(
        IEnumerable<DigestCandidate> candidates, DateOnly weekStart, IReadOnlyDictionary<Guid, int> participantsAtLastSummary, decimal notableShare,
        IReadOnlySet<string>? inCommittee = null) =>
        Order(candidates.Where(c => Eligible(c)
            && (ForEveryone(c, weekStart, participantsAtLastSummary, notableShare) || (inCommittee?.Contains(c.BillNumber) ?? false))));

    /// <summary>
    /// A weekly summary's bill goes to every recipient when it is planned in the plenary that week or changed notably; a bill
    /// there only for its committee day goes only to that committee's members (design 8.32.5).
    /// </summary>
    public static bool ForEveryone(DigestCandidate c, DateOnly weekStart, IReadOnlyDictionary<Guid, int> participantsAtLastSummary, decimal notableShare) =>
        PlannedInWeek(c, weekStart)
        || ChangedNotably(c.For + c.Against, participantsAtLastSummary.TryGetValue(c.RecordId, out var last) ? last : null, notableShare);

    /// <summary>
    /// The before-vote summary: eligible records whose bill is planned for that sitting at a stage that is voted on, on an earlier
    /// day's agenda too or not, unless that week's Monday summary already covered the same sitting for them.
    /// </summary>
    public static IReadOnlyList<DigestCandidate> BeforeVoteItems(
        IEnumerable<DigestCandidate> candidates, DateOnly sitting, IReadOnlySet<Guid> coveredByMonday) =>
        Order(candidates.Where(c => Eligible(c) && StillOnSitting(c, sitting) && !coveredByMonday.Contains(c.RecordId))
            .Select(c => c with { Planned = VotedOn(c, sitting) }));

    /// <summary>
    /// The summary before a committee's sitting (design 8.32.5, owner 2026-12-23): the bills on their main committee's agenda that
    /// day (<paramref name="onAgenda"/>, by bill number) that are eligible or that a well supported proposal brings in
    /// (<paramref name="broughtByProposal"/>, by bill number), except those no member of the committee is left to get
    /// (<paramref name="withoutRecipient"/>: Monday's summary held them for all). A held bill is in no summary.
    /// </summary>
    public static IReadOnlyList<DigestCandidate> BeforeCommitteeItems(
        IEnumerable<DigestCandidate> candidates, IReadOnlySet<string> onAgenda, IReadOnlySet<string> broughtByProposal, IReadOnlySet<Guid> withoutRecipient) =>
        Order(candidates.Where(c => !c.Held && onAgenda.Contains(c.BillNumber) && !withoutRecipient.Contains(c.RecordId)
            && (c.ReachedThreshold || broughtByProposal.Contains(c.BillNumber))));

    /// <summary>
    /// Whether a bill's most supported named proposal brings it into the summary before its committee's sitting although the
    /// bill is below its own threshold (<c>Digest:ProposalBringsBill</c>, design 8.33.5).
    /// </summary>
    public static bool BroughtByProposal(DigestProposals? proposals, int minimum) => proposals is { Named: [var most, ..] } && most.Supporters >= minimum;

    /// <summary>
    /// Why a bill of a prepared summary does not go with it, as things are now (<see cref="DigestLeaving"/>; null: it goes). The
    /// summary's sending and the moderators' screen both decide by this (design 8.19.2, 8.32.5): the record is no longer open
    /// (<paramref name="now"/> is null) or held; a before-vote summary's bill is no longer planned for its sitting; a
    /// before-committee one's committee no longer has it that day (<paramref name="plan"/>), or it is below its threshold with no
    /// proposal left to name; or, there only for its committee day, it has no member of the committee left to go to
    /// (<paramref name="hasRecipient"/> is false).
    /// </summary>
    public static string? Leaves(
        string kind, DateOnly? sitting, DigestCandidate? now, string? committee, DigestCommitteePlan? plan, DigestProposals? proposals, bool hasRecipient) =>
        now is null ? DigestLeaving.Closed
        : now.Held ? DigestLeaving.Held
        : kind == BeforeVote && sitting is { } vote && !StillOnSitting(now, vote) ? DigestLeaving.Moved
        : kind == BeforeCommittee && sitting is { } day && !(plan is { } p && p.Day == day && p.Committee == committee) ? DigestLeaving.Moved
        : kind == BeforeCommittee && !now.ReachedThreshold && proposals is not { Named.Count: > 0 } ? DigestLeaving.Support
        : hasRecipient ? null
        : DigestLeaving.Recipients;

    /// <summary>
    /// Most relevant first (design 8.4): bills on the agenda in the coming days by date, then the rest by participation.
    /// Each MP's own order then puts the bills of their committees first (<see cref="SendingRules.OrderForMp"/>).
    /// </summary>
    public static IReadOnlyList<DigestCandidate> Order(IEnumerable<DigestCandidate> items) =>
        items.OrderBy(c => c.Planned is null)
            .ThenBy(c => c.Planned?.Date)
            .ThenByDescending(c => c.For + c.Against)
            .ThenBy(c => c.BillNumber, StringComparer.Ordinal)
            .ToList();

    /// <summary>The Mondays whose weekly summary is still to be made, as far as the Seimas's sittings are known (<see cref="NextSendingDay"/>).</summary>
    public static IEnumerable<DateOnly> WeeksToCome(DateOnly today, IReadOnlySet<DateOnly> sittingDays, IReadOnlySet<DateOnly> weeklyMade)
    {
        for (var monday = WeeklySendingDay(today); monday <= today.AddDays(SittingsKnownDays); monday = monday.AddDays(7))
        {
            if (!weeklyMade.Contains(monday) && sittingDays.Any(d => d >= monday && d < monday.AddDays(7)))
            {
                yield return monday;
            }
        }
    }

    /// <summary>
    /// The day the next summary that would hold a record goes (design 8.12.2, owner 2026-11-18: the bill's page says it once
    /// the threshold is reached), by the rules of 8.4 as they stand now, for a record no prepared summary holds yet: the
    /// weekly summary of the first week from now that has a known sitting and is not prepared yet, when the record is planned
    /// that week, has a committee day in it as the main committee's, or changed notably since its last summary; the before-vote summary of the first of its planned sittings at a voted stage,
    /// unless that week's Monday summary holds it (one already made, or one still to come, which holds every eligible record
    /// planned that week); whichever goes first. The summary before a committee's sitting (8.32.5) is named only once it is
    /// prepared. Null when the record is not eligible or no such summary is known yet (the
    /// Seimas's sittings are known about 10 days ahead; a time setting may be off). Moderators may still hold the bill or
    /// decline the summary, and the agenda may move, so the day is a plan.
    /// </summary>
    public static DateOnly? NextSendingDay(DigestCandidate candidate, NextSummaryFacts facts)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(facts);
        if (!Eligible(candidate))
        {
            return null;
        }

        var today = VilniusTime.DateOf(facts.Now);
        var firstMonday = WeeklySendingDay(today);
        DateOnly? weekly = null;
        if (facts.WeeklyAt is not null)
        {
            var notably = ChangedNotably(candidate.For + candidate.Against, facts.ParticipantsAtLastSummary, facts.NotableShare);
            weekly = WeeksToCome(today, facts.SittingDays, facts.WeeklyMade).Where(w => notably || PlannedInWeek(candidate, w) || facts.CommitteeWeeks.Contains(w)).Select(w => (DateOnly?)w).FirstOrDefault();
        }

        DateOnly? beforeVote = null;
        if (facts.BeforeVoteAt is not null)
        {
            foreach (var sitting in candidate.PlannedDays.Where(p => p.Stage is not null && p.Date > today).Select(p => p.Date))
            {
                var day = WorkingDayBefore(sitting);
                var weekStart = WeekStart(sitting);
                var mondayToCome = facts.WeeklyAt is not null && weekStart >= firstMonday && !facts.WeeklyMade.Contains(weekStart);
                if (day >= today && facts.SittingDays.Contains(sitting) && !facts.BeforeVoteMade.Contains(sitting)
                    && !facts.CoveredByMonday.Contains(sitting) && !mondayToCome)
                {
                    beforeVote = day;
                    break;
                }
            }
        }

        return (weekly, beforeVote) switch
        {
            ({ } w, { } b) => w < b ? w : b,
            ({ } w, null) => w,
            (null, { } b) => b,
            _ => null,
        };
    }

    /// <summary>The ceiling per MP: at most so many summaries a week; an urgent one may exceed it by one.</summary>
    public static bool WithinCeiling(int alreadyThisWeek, int maxPerWeek, bool urgent) =>
        alreadyThisWeek < maxPerWeek || (urgent && alreadyThisWeek < maxPerWeek + 1);
}

/// <summary>What the pass that decides a weekly, before-vote or before-committee summary does with it (<see cref="DigestRules.OnPreparation"/>).</summary>
internal enum DigestPreparation
{
    /// <summary>Its bills and arguments are fixed and it goes at its time.</summary>
    Prepare,

    /// <summary>Nothing qualified: it is recorded <c>dropped</c>, with no bill, and counts as made.</summary>
    Drop,
}

/// <summary>
/// What <see cref="DigestRules.NextSendingDay"/> reads besides the record: the time now, the time settings ("off" as null),
/// the sitting days known from today; the Mondays whose weekly summary is made (any status) and
/// the sittings whose before-vote summary is made; the sittings that week's Monday summary already holds the record
/// for; the Mondays of the weeks its main committee has it on a sitting's agenda; its participants in its last counting summary
/// (none: never in one); and <c>Digest:NotableChange</c>.
/// </summary>
internal sealed record NextSummaryFacts(
    DateTimeOffset Now,
    TimeOnly? WeeklyAt,
    TimeOnly? BeforeVoteAt,
    IReadOnlySet<DateOnly> SittingDays,
    IReadOnlySet<DateOnly> WeeklyMade,
    IReadOnlySet<DateOnly> BeforeVoteMade,
    IReadOnlySet<DateOnly> CoveredByMonday,
    IReadOnlySet<DateOnly> CommitteeWeeks,
    int? ParticipantsAtLastSummary,
    decimal NotableShare);
