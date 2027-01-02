using Lt2.Appeals.Application;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.DemoData;

/// <summary>One invented participant's side, for the demonstration data.</summary>
public sealed record InventedPosition(Guid UserId, string Side, DateTimeOffset MemberSince, DateTimeOffset? TakenAt = null);

/// <summary>One invented argument and who marked it "Man svarbu".</summary>
public sealed record InventedReason(Guid AuthorUserId, string Side, string Text, IReadOnlyList<Guid> EndorsedBy);

/// <summary>
/// A bill's record with its positions and arguments, for the demonstration data. The description is a moderator's and the
/// record has the default threshold (design 8.12).
/// </summary>
public sealed record InventedRecordSpec(
    string BillNumber,
    string Description,
    DateTimeOffset OpenedAt,
    IReadOnlyList<InventedPosition> Positions,
    IReadOnlyList<InventedReason> Reasons)
{
    /// <summary>The reason of an invented AI mark "Aktualus" (design 8.13.4); null for a bill not judged.</summary>
    public string? BroadInterestReason { get; init; }

    /// <summary>The invented AI tags (design 8.13.5); none for a bill not tagged.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}

/// <summary>What the demonstration seeding found or did.</summary>
public enum InventedRecordOutcome
{
    Created,

    /// <summary>The demonstration record is already there (its first invented participant has a side on it); nothing changed.</summary>
    AlreadyThere,

    /// <summary>The bill already has a record that is not the demonstration's; nothing changed.</summary>
    BillTaken,
}

/// <summary>
/// The demonstration's records (<c>--demo-appeal</c>, <c>--demo-sides-for</c>, under their refusals), written through the
/// Appeals module's own model, under the bill's lock as every write to a record (design 6.8). The bill's record is the one the
/// module finds (<see cref="AppealReads.FindRecordAsync"/>); a record closes as the closing job closes it
/// (<see cref="ClosingRules.Close"/> with the counts <see cref="AppealReads"/> counts, at the closing moment).
/// </summary>
public static class InventedRecord
{
    private const int Chunk = 5000;

    /// <summary>
    /// Gives a bill an invented description with the source <c>ai</c> (design 8.13: the label "Sukurta DI · žmonių
    /// neperžiūrėta" seen locally without a provider), as the summary job stores it: the record found or created as the module
    /// creates it, the description only where the job's rule (<see cref="SummaryRules.IsDue"/>) would write one, in the public
    /// history without a person, with the official text's address and the day, and the readable title in the search copy.
    /// </summary>
    public static async Task<InventedRecordOutcome> SeedAiDescriptionAsync(
        DemoModules modules, string billNumber, string text, string plainTitle, string? address, IReadOnlyList<string> tags, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        using var moment = modules.At(at);
        await using var scope = modules.Scope();
        await using var db = await Context(scope, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var ensured = await DemoModules.Get<BillRecords>(scope).EnsureAsync(db, billNumber, cancellationToken, forWrite: true);
        if (!ensured.IsSuccess)
        {
            return InventedRecordOutcome.BillTaken;
        }

        var record = ensured.Value;
        if (record.Description == text)
        {
            return InventedRecordOutcome.AlreadyThere;
        }

        var touched = await db.Revisions.AnyAsync(
            r => r.EntityKind == "record" && r.EntityId == record.Id && r.Field == "description" && r.ChangedByUserId != null, cancellationToken);
        if (!SummaryRules.IsDue(record.Status, record.Description, touched, null, at))
        {
            return InventedRecordOutcome.BillTaken;
        }

        db.Revisions.Add(AppealsService.Revise("record", record.Id, "description", null, text, null, at));
        db.Revisions.Add(AppealsService.Revise("record", record.Id, "plain_title", null, plainTitle, null, at));
        record.Description = text;
        record.PlainTitle = plainTitle;
        record.DescriptionSource = DescriptionSources.Ai;
        record.DescriptionUrl = address is not null && RecordRules.CheckDescriptionUrl(address) is null ? RecordRules.NormaliseDescriptionUrl(address) : null;
        record.DescriptionAt = at;
        (record.Tags, record.TagsBy) = ([.. tags], TagGivers.Ai);
        record.ChangedAt = at;
        await BillCards.WriteAsync(db, DemoModules.Get<IBillCatalogue>(scope), billNumber, plainTitle, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return InventedRecordOutcome.Created;
    }

    public static async Task<InventedRecordOutcome> SeedAsync(DemoModules modules, InventedRecordSpec spec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Positions.Any(p => !Sides.IsSide(p.Side)) || spec.Reasons.Any(r => !Sides.IsSide(r.Side)))
        {
            throw new ArgumentException("Every side is for or against.", nameof(spec));
        }

        await using var scope = modules.Scope();
        await using var db = await Context(scope, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.BillAsync(db, spec.BillNumber, cancellationToken);
        if (await AppealReads.FindRecordAsync(db, spec.BillNumber, tracking: false, cancellationToken) is { } existing)
        {
            var first = spec.Positions.Count > 0 ? spec.Positions[0].UserId : Guid.Empty;
            return await db.Positions.AnyAsync(p => p.RecordId == existing.Id && p.UserId == first, cancellationToken)
                ? InventedRecordOutcome.AlreadyThere
                : InventedRecordOutcome.BillTaken;
        }

        var recordId = Guid.CreateVersion7(spec.OpenedAt);
        var published = spec.OpenedAt;
        db.BillRecords.Add(new BillRecord
        {
            Id = recordId,
            BillNumber = AppealReads.NormaliseBillNumber(spec.BillNumber),
            Description = spec.Description,
            DescriptionSource = DescriptionSources.Moderator,
            DescriptionAt = published,
            BroadInterest = spec.BroadInterestReason is null ? null : true,
            BroadInterestReason = spec.BroadInterestReason,
            BroadInterestBy = spec.BroadInterestReason is null ? null : InterestJudges.Ai,
            Tags = [.. spec.Tags],
            TagsBy = spec.Tags.Count == 0 ? null : TagGivers.Ai,
            Status = BillRecordStatuses.Open,
            OpenedAt = spec.OpenedAt,
            PublishedAt = published,
            ThresholdSetBy = ThresholdSetters.Default,
            ChangedAt = published,
        });
        await db.SaveChangesAsync(cancellationToken);

        await AddRangeAsync(db, spec.Positions.Select(p =>
        {
            var at = p.TakenAt is { } taken && taken > published && taken > p.MemberSince ? taken : (p.MemberSince > published ? p.MemberSince : published);
            return new Position { RecordId = recordId, UserId = p.UserId, Side = p.Side, CreatedAt = at, ChangedAt = at, MemberSince = p.MemberSince };
        }), cancellationToken);

        var reasonAt = published;
        foreach (var r in spec.Reasons)
        {
            reasonAt = reasonAt.AddMinutes(7);
            var reasonId = Guid.CreateVersion7(reasonAt);
            db.Reasons.Add(PublishedReason(reasonId, recordId, r.Side, r.AuthorUserId, r.Text, reasonAt));
            await db.SaveChangesAsync(cancellationToken);

            // Nobody marks their own argument (owner, 2026-11-17), the invented members neither.
            var at = reasonAt;
            await AddRangeAsync(db, r.EndorsedBy.Where(u => u != r.AuthorUserId)
                .Select(u => new Endorsement { ReasonId = reasonId, UserId = u, RecordId = recordId, CreatedAt = at }), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return InventedRecordOutcome.Created;
    }

    /// <summary>
    /// Design 8.26.5, <c>--demo-sides-for</c> only: gives one account a side on each of these bills whose record is closed,
    /// dated before the record closed (at <c>Placed</c>, 0 to 1, of the time between its opening and two hours before it
    /// closed), and adds it to the frozen counts as the closing job would have counted it (older than 30 days by
    /// <paramref name="memberSince"/> at the closing, <see cref="CountRules.EstablishedBefore"/>). A bill where the account
    /// already has a side, or whose record is not closed, is left as it is, so running it again changes nothing. Returns the
    /// sides given for and against.
    /// </summary>
    public static async Task<(int For, int Against)> GiveClosedSidesAsync(
        DemoModules modules, Guid userId, DateTimeOffset memberSince, IReadOnlyList<(string Bill, string Side, double Placed)> sides, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(sides);
        if (sides.Any(s => !Sides.IsSide(s.Side) || s.Placed is < 0 or > 1))
        {
            throw new ArgumentException("Every side is for or against, placed between 0 and 1.", nameof(sides));
        }

        await using var scope = modules.Scope();
        await using var db = await Context(scope, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (given, against) = (0, 0);
        foreach (var (bill, side, placed) in sides)
        {
            await AdvisoryLocks.BillAsync(db, bill, cancellationToken);
            var record = await AppealReads.FindRecordAsync(db, bill, tracking: true, cancellationToken);
            if (record is not { Status: BillRecordStatuses.Closed, ClosedAt: { } closed }
                || await db.Positions.AnyAsync(p => p.RecordId == record.Id && p.UserId == userId, cancellationToken))
            {
                continue;
            }

            var opened = record.PublishedAt ?? record.OpenedAt;
            var latest = closed.AddHours(-2);
            var at = latest > opened ? opened + TimeSpan.FromTicks((long)((latest - opened).Ticks * placed)) : opened;
            db.Positions.Add(new Position { RecordId = record.Id, UserId = userId, Side = side, CreatedAt = at, ChangedAt = at, MemberSince = memberSince });
            var isFor = side == Sides.For ? 1 : 0;
            var older = memberSince <= CountRules.EstablishedBefore(closed) ? 1 : 0;
            record.ClosedFor = (record.ClosedFor ?? 0) + isFor;
            record.ClosedForOlderThan30Days = (record.ClosedForOlderThan30Days ?? 0) + (isFor * older);
            record.ClosedAgainst = (record.ClosedAgainst ?? 0) + 1 - isFor;
            record.ClosedAgainstOlderThan30Days = (record.ClosedAgainstOlderThan30Days ?? 0) + ((1 - isFor) * older);
            record.ChangedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            given += isFor;
            against += 1 - isFor;
        }

        await transaction.CommitAsync(cancellationToken);
        return (given, against);
    }

    /// <summary>
    /// Closes the bill's open record as the closing job closes it (design 8.1, 8.26.5), at <paramref name="at"/>: the counts
    /// the module counts at that moment, frozen by <see cref="ClosingRules.Close"/>, with the closing vote. Returns whether it
    /// closed; an already closed record, or none, is left as it is.
    /// </summary>
    public static async Task<bool> CloseAsync(DemoModules modules, string billNumber, long closingVoteId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        using var moment = modules.At(at);
        await using var scope = modules.Scope();
        await using var db = await Context(scope, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.BillAsync(db, billNumber, cancellationToken);
        var record = await AppealReads.FindRecordAsync(db, billNumber, tracking: true, cancellationToken);
        if (record is null || !ClosingRules.ShouldClose(record.Status, closingVoteId))
        {
            return false;
        }

        var counts = (await DemoModules.Get<AppealReads>(scope).CountsAsync(db, [record.Id], cancellationToken))[record.Id];
        ClosingRules.Close(record, counts, at, ClosingReasons.Vote, closingVoteId, null, null);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    internal static Reason PublishedReason(Guid id, Guid recordId, string side, Guid author, string text, DateTimeOffset at) => new()
    {
        Id = id,
        RecordId = recordId,
        Side = side,
        AuthorUserId = author,
        Text = text,
        Status = ReasonStatuses.Published,
        SeenAt = at,
        ScreeningFlags = [],
        CreatedAt = at,
        FirstPublicAt = at,
    };

    internal static async Task<AppealsDb> Context(AsyncServiceScope scope, CancellationToken ct)
    {
        return await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppealsDb>>().CreateDbContextAsync(ct);
    }

    /// <summary>Adds many rows in parts, each saved and forgotten, in the caller's transaction; the context tracks nothing else then.</summary>
    internal static async Task AddRangeAsync<T>(DbContext db, IEnumerable<T> rows, CancellationToken ct)
        where T : class
    {
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            foreach (var part in rows.Chunk(Chunk))
            {
                db.Set<T>().AddRange(part);
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
            }
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = true;
        }
    }
}
