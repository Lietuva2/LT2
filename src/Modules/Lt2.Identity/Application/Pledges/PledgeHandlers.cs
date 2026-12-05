using System.Text.Json;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Lt2.Identity.Application.Pledges;

/// <summary>
/// Pledges towards a goal (design 8.30). A pledge is an address, an amount and a kind; nobody sees one, staff included: the page
/// and the administrators get totals. A member pledges in one step; a visitor's pledge (or its withdrawal) waits in
/// <c>pledge_request</c> for the code emailed to the address, with the sign-in code's form, lifetime, attempts and per-address
/// limits, and the answer is the same whatever the address has. Every change of one address's pledge holds the address's lock;
/// closing a campaign emails every pledger and deletes the pledges in one transaction. Nothing here logs an address or a code.
/// A context of its own per operation.
/// </summary>
internal sealed partial class PledgeHandlers(
    IDbContextFactory<IdentityDb> contexts,
    BotCheck botCheck,
    IOutbox outbox,
    IAuditLog audit,
    ISettings settings,
    TimeProvider clock,
    PledgeCampaignMemo memo,
    IPaymentProvider payments,
    ILogger<PledgeHandlers> logger) : IPledges
{
    /// <summary>The campaign's page (design 8.30.3).</summary>
    public const string PagePath = "/parama";

    /// <summary>Every failure of a typed code (wrong, used, expired, exhausted, none asked for): one answer.</summary>
    internal static readonly Error InvalidCode = Error.Validation("pledge.code-invalid", "code");

    internal static readonly Error NotOpen = Error.Conflict("pledge.not-open");

    private static readonly Error MemberRequired = Error.Forbidden("member.required");

    /// <summary>Read through <see cref="PledgeCampaignMemo"/>: the line at the top of every page asks on every request.</summary>
    public async Task<PledgeCampaignInfo?> CurrentAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (memo.Get(now) is { } kept)
        {
            return kept.Info;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var campaign = await CurrentCampaignAsync(db, cancellationToken);
        var info = campaign is null ? null : await InfoAsync(db, campaign, cancellationToken);
        memo.Set(info, now);
        return info;
    }

    public async Task<PledgeInfo?> MineAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var campaign = await CurrentCampaignAsync(db, cancellationToken);
        var address = await AddressAsync(db, userId, cancellationToken);
        if (campaign is null || campaign.ClosedAt is not null || address is null)
        {
            return null;
        }

        return await db.Pledges.AsNoTracking()
            .Where(p => p.CampaignId == campaign.Id && p.NormalizedEmail == address.Value.Normalized)
            .Select(p => new PledgeInfo(p.Amount, p.Kind, p.Months, p.Reference, p.Paid))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<Result<Unit>> PledgeAsMemberAsync(Guid userId, NewPledge pledge, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pledge);
        if (PledgeRules.CheckPledge(pledge.Amount, pledge.Kind, pledge.Months) is { } refused)
        {
            return Error.Validation(refused, Field(refused));
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (!await Members.IsMemberAsync(db, userId, cancellationToken) || await AddressAsync(db, userId, cancellationToken) is not { } address)
        {
            return MemberRequired;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.EmailAddressAsync(db, address.Normalized, cancellationToken);
        if (await OpenCampaignAsync(db, cancellationToken) is not { } campaign)
        {
            return NotOpen;
        }

        var reference = await ReplaceAsync(db, campaign, userId, address.Email, address.Normalized, pledge, cancellationToken);
        await outbox.EnqueueAsync(
            OutboxMessage.Create(
                MessageKinds.PledgeConfirmedEmail,
                Confirmed(campaign, address.Email, pledge.Amount, pledge.Kind, PledgeRules.MonthsOf(pledge.Kind, pledge.Months), reference, member: true)),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return Result.Ok();
    }

    public async Task<Result<Unit>> WithdrawAsMemberAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (!await Members.IsMemberAsync(db, userId, cancellationToken) || await AddressAsync(db, userId, cancellationToken) is not { } address)
        {
            return MemberRequired;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.EmailAddressAsync(db, address.Normalized, cancellationToken);
        if (await OpenCampaignAsync(db, cancellationToken) is not { } campaign)
        {
            return NotOpen;
        }

        await DeletePledgeAsync(db, campaign.Id, address.Normalized, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return Result.Ok();
    }

    public async Task<Result<Unit>> RequestAsync(string email, NewPledge? pledge, string? botCheckSolution, CancellationToken cancellationToken)
    {
        // Design 6.4: the bot check before anything about the address is looked up.
        if (await botCheck.CheckAsync(botCheckSolution, cancellationToken) is { } notChecked)
        {
            return notChecked;
        }

        if (pledge is not null && PledgeRules.CheckPledge(pledge.Amount, pledge.Kind, pledge.Months) is { } refused)
        {
            return Error.Validation(refused, Field(refused));
        }

        var normalized = EmailAddress.Normalize(email);
        if (normalized is null)
        {
            return Error.Validation("email.invalid", "email");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await OpenCampaignAsync(db, cancellationToken) is not { } campaign)
        {
            return NotOpen;
        }

        // The address's limits are the sign-in code's two settings, counted under its lock (design 6.8). Beyond them nothing is
        // sent and the answer is the same.
        await IdentityLocks.EmailAddressAsync(db, normalized, cancellationToken);
        var now = clock.GetUtcNow();
        var limits = new CodeLimits(
            await settings.GetAsync(SettingKeys.SignInCodesPerHour, cancellationToken),
            await settings.GetAsync(SettingKeys.SignInCodesPerDay, cancellationToken));
        var inLastHour = await db.PledgeRequests.CountAsync(r => r.NormalizedEmail == normalized && r.CreatedAt > now - SignInCodeRules.Hour, cancellationToken);
        var inLastDay = await db.PledgeRequests.CountAsync(r => r.NormalizedEmail == normalized && r.CreatedAt > now - SignInCodeRules.Day, cancellationToken);
        if (!SignInCodeRules.MayIssue(inLastHour, inLastDay, limits))
        {
            logger.LogWarning("Pledge code limit reached for an address; no email sent");
            await transaction.CommitAsync(cancellationToken);
            memo.Clear();
            return Result.Ok();
        }

        // The newest request replaces the earlier ones.
        await db.PledgeRequests
            .Where(r => r.NormalizedEmail == normalized && r.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ConsumedAt, now), cancellationToken);

        var id = Ids.New(clock);
        var code = SignInCodeRules.Generate();
        var kind = pledge?.Kind ?? PledgeKinds.Once;
        db.PledgeRequests.Add(new PledgeRequest
        {
            Id = id,
            CampaignId = campaign.Id,
            Email = email.Trim(),
            NormalizedEmail = normalized,
            Amount = pledge?.Amount ?? 0,
            Kind = kind,
            Months = pledge is null ? 1 : PledgeRules.MonthsOf(kind, pledge.Months),
            Withdraw = pledge is null,
            CodeHash = SignInCodeRules.Hash(id, code),
            CreatedAt = now,
            ExpiresAt = now + SignInCodeRules.Lifetime,
        });
        await db.SaveChangesAsync(cancellationToken);
        await outbox.EnqueueAsync(
            OutboxMessage.Create(
                MessageKinds.PledgeCodeEmail,
                new PledgeCodeEmail(email.Trim(), code, (int)SignInCodeRules.Lifetime.TotalMinutes, campaign.Title, pledge is null)),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return Result.Ok();
    }

    public async Task<Result<string?>> ConfirmAsync(string email, string code, CancellationToken cancellationToken)
    {
        var normalized = EmailAddress.Normalize(email);
        if (normalized is null || string.IsNullOrWhiteSpace(code))
        {
            return InvalidCode;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var request = await db.PledgeRequests.AsNoTracking()
            .Where(r => r.NormalizedEmail == normalized && r.ConsumedAt == null && r.CodeHash != null)
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return InvalidCode;
        }

        var check = SignInCodeRules.Check(request.Id, request.CodeHash, request.ExpiresAt, request.FailedAttempts, request.ConsumedAt, code.Trim(), now);
        if (check == CodeCheck.Mismatch)
        {
            await db.PledgeRequests
                .Where(r => r.Id == request.Id && r.FailedAttempts < SignInCodeRules.MaxAttempts)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.FailedAttempts, r => r.FailedAttempts + 1), cancellationToken);
        }

        if (check != CodeCheck.Valid)
        {
            return InvalidCode;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.EmailAddressAsync(db, normalized, cancellationToken);

        // Used up atomically: of two requests with the right code, only one goes on.
        var consumed = await db.PledgeRequests
            .Where(r => r.Id == request.Id && r.ConsumedAt == null && r.FailedAttempts < SignInCodeRules.MaxAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ConsumedAt, now), cancellationToken);
        if (consumed != 1)
        {
            return InvalidCode;
        }


        var campaign = await OpenCampaignAsync(db, cancellationToken);
        if (campaign is null || campaign.Id != request.CampaignId)
        {
            await transaction.CommitAsync(cancellationToken);
            memo.Clear();
            return NotOpen;
        }

        string? reference = null;
        if (request.Withdraw)
        {
            await DeletePledgeAsync(db, campaign.Id, normalized, cancellationToken);
        }
        else
        {
            var pledge = new NewPledge(request.Amount, request.Kind, request.Months);
            reference = await ReplaceAsync(db, campaign, null, request.Email, normalized, pledge, cancellationToken);
            await outbox.EnqueueAsync(
                OutboxMessage.Create(
                    MessageKinds.PledgeConfirmedEmail,
                    Confirmed(campaign, request.Email, request.Amount, request.Kind, request.Months, reference, member: false)),
                transaction.GetDbTransaction(),
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return reference;
    }

    public async Task<IReadOnlyList<PledgeCampaignInfo>> CampaignsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var campaigns = await db.PledgeCampaigns.AsNoTracking().OrderByDescending(c => c.CreatedAt).ToListAsync(cancellationToken);
        var list = new List<PledgeCampaignInfo>(campaigns.Count);
        foreach (var campaign in campaigns)
        {
            list.Add(await InfoAsync(db, campaign, cancellationToken));
        }

        return list;
    }

    public async Task<Result<Guid>> OpenAsync(PledgeCampaignDraft draft, StaffActor staff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(staff);
        if (PledgeRules.CheckCampaign(draft.Title, draft.Text, draft.Goal, draft.LastDay, VilniusTime.Today(clock)) is { } refused)
        {
            return Error.Validation(refused.Code, refused.Field);
        }

        if (PledgeRules.CheckMilestones(Steps(draft)) is { } badSteps)
        {
            return Error.Validation(badSteps, "milestones");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.PledgeCampaignsAsync(db, cancellationToken);
        if (await db.PledgeCampaigns.AnyAsync(c => c.ClosedAt == null, cancellationToken))
        {
            return Error.Conflict("pledge.campaign-not-closed");
        }

        var campaign = new PledgeCampaign
        {
            Id = Ids.New(clock),
            Title = draft.Title.Trim(),
            Text = draft.Text.Trim(),
            Goal = draft.Goal,
            LastDay = draft.LastDay,
            CreatedAt = clock.GetUtcNow(),
        };
        db.PledgeCampaigns.Add(campaign);
        AddMilestones(db, campaign.Id, draft);
        await db.SaveChangesAsync(cancellationToken);
        await AuditAsync("pledge.campaign-opened", campaign.Id, new { goal = campaign.Goal, lastDay = campaign.LastDay, milestones = draft.Milestones.Count }, staff, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return campaign.Id;
    }

    public async Task<Result<Unit>> EditAsync(Guid id, PledgeCampaignDraft draft, StaffActor staff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(staff);
        if (PledgeRules.CheckCampaign(draft.Title, draft.Text, draft.Goal, draft.LastDay, VilniusTime.Today(clock)) is { } refused)
        {
            return Error.Validation(refused.Code, refused.Field);
        }

        if (PledgeRules.CheckMilestones(Steps(draft)) is { } badSteps)
        {
            return Error.Validation(badSteps, "milestones");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.PledgeCampaignAsync(db, id, cancellationToken);
        var campaign = await db.PledgeCampaigns.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (campaign is null)
        {
            return Error.NotFound("pledge.campaign-not-found");
        }

        if (campaign.ClosedAt is not null)
        {
            return Error.Conflict("pledge.campaign-closed");
        }

        campaign.Title = draft.Title.Trim();
        campaign.Text = draft.Text.Trim();
        campaign.Goal = draft.Goal;
        campaign.LastDay = draft.LastDay;
        await db.PledgeMilestones.Where(m => m.CampaignId == id).ExecuteDeleteAsync(cancellationToken);
        AddMilestones(db, id, draft);
        await db.SaveChangesAsync(cancellationToken);
        await AuditAsync("pledge.campaign-edited", id, new { goal = campaign.Goal, lastDay = campaign.LastDay, milestones = draft.Milestones.Count }, staff, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return Result.Ok();
    }

    public async Task<Result<Unit>> CloseAsync(Guid id, string outcome, StaffActor staff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(staff);
        if (!CampaignOutcomes.All.Contains(outcome))
        {
            return Error.Validation("pledge.outcome", "outcome");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.PledgeCampaignAsync(db, id, cancellationToken);
        var campaign = await db.PledgeCampaigns.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (campaign is null)
        {
            return Error.NotFound("pledge.campaign-not-found");
        }

        if (campaign.ClosedAt is not null)
        {
            return Error.Conflict("pledge.campaign-closed");
        }

        // Design 8.30.1: once the pay link went out, the campaign can close only reached.
        if (campaign.PayLinkSentAt is not null && outcome != CampaignOutcomes.Reached)
        {
            return Error.Conflict("pledge.link-sent");
        }

        // A member's outcome goes to the account's address at sending; a visitor's to the address confirmed.
        var pledges = await db.Pledges.AsNoTracking()
            .Where(p => p.CampaignId == id)
            .GroupJoin(db.Users.AsNoTracking(), p => p.UserId, u => (Guid?)u.Id, (p, users) => new { p, users })
            .SelectMany(x => x.users.DefaultIfEmpty(), (x, u) => new { x.p.Email, x.p.Amount, x.p.Kind, x.p.Months, x.p.Reference, x.p.Paid, Account = u == null ? null : u.Email })
            .ToListAsync(cancellationToken);
        var reached = outcome == CampaignOutcomes.Reached;
        var messages = pledges
            .Where(p => (p.Account ?? p.Email) is not null)
            .Select(p => OutboxMessage.Create(
                MessageKinds.PledgeOutcomeEmail,
                new PledgeOutcomeEmail((p.Account ?? p.Email)!, campaign.Title, reached, p.Amount, p.Kind, p.Months, p.Reference, p.Paid,
                    reached ? PledgeRules.KeepUntil(VilniusTime.Today(clock), p.Kind, p.Months) : null,
                    reached && PaymentRules.PayNow(p.Amount, p.Kind, p.Months, p.Paid) > 0 ? PayPath(p.Reference) : null)))
            .ToList();
        if (messages.Count > 0)
        {
            await outbox.EnqueueManyAsync(messages, transaction.GetDbTransaction(), cancellationToken);
        }

        campaign.ClosedSum = (int)Math.Min(int.MaxValue, pledges.Sum(p => PledgeRules.Counted(p.Amount, p.Kind, p.Months)));
        campaign.ClosedCount = pledges.Count;
        campaign.ClosedAt = clock.GetUtcNow();
        campaign.Outcome = outcome;
        var paid = pledges.Sum(p => (long)p.Paid);
        if (!reached && paid > 0)
        {
            // Unreached: the pledges go, and what was paid against them stays counted as received.
            campaign.Received = (int)Math.Min(int.MaxValue, (campaign.Received ?? 0) + paid);
            campaign.ReceivedOn ??= VilniusTime.Today(clock);
        }

        await db.SaveChangesAsync(cancellationToken);

        // Design 8.30.1: reached, the pledges stay for the payments, each with its address or account until it is paid in full
        // or its last day for reminders has passed (one paid in full already goes now); unreached, they go. The waiting
        // requests go either way.
        if (reached)
        {
            var closedOn = VilniusTime.Today(clock);
            foreach (var pledge in await db.Pledges.Where(p => p.CampaignId == id).ToListAsync(cancellationToken))
            {
                pledge.KeepUntil = PledgeRules.KeepUntil(closedOn, pledge.Kind, pledge.Months);

                // The outcome email carried the pay link: the monthly emails count from it.
                pledge.RemindedAt = campaign.ClosedAt;
                ForgetWhenPaid(pledge);
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            await db.Pledges.Where(p => p.CampaignId == id).ExecuteDeleteAsync(cancellationToken);
        }

        await db.PledgeRequests.Where(r => r.CampaignId == id).ExecuteDeleteAsync(cancellationToken);
        await AuditAsync("pledge.campaign-closed", id, new { outcome, pledges = pledges.Count }, staff, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return Result.Ok();
    }

    public async Task<Result<Unit>> SetReceivedAsync(Guid id, int? received, StaffActor staff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(staff);
        if (received is < 0 or > PledgeRules.GoalMax)
        {
            return Error.Validation("pledge.received", "received");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.PledgeCampaignAsync(db, id, cancellationToken);
        var campaign = await db.PledgeCampaigns.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (campaign is null)
        {
            return Error.NotFound("pledge.campaign-not-found");
        }

        campaign.Received = received;
        campaign.ReceivedOn = received is null ? null : VilniusTime.Today(clock);
        await db.SaveChangesAsync(cancellationToken);
        await AuditAsync("pledge.received", id, new { received }, staff, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return Result.Ok();
    }

    public async Task<Result<PledgePaymentInfo>> PaymentAsync(Guid id, string reference, CancellationToken cancellationToken)
    {
        if (PledgeRules.ReadReference(reference) is not { } code)
        {
            return ReferenceUnknown;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var pledge = await db.Pledges.AsNoTracking().FirstOrDefaultAsync(p => p.CampaignId == id && p.Reference == code, cancellationToken);
        return pledge is null ? ReferenceUnknown : Payment(pledge);
    }

    public async Task<Result<PledgePaymentInfo>> AddPaymentAsync(Guid id, string reference, int add, StaffActor staff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(staff);
        if (PledgeRules.ReadReference(reference) is not { } code)
        {
            return ReferenceUnknown;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.PledgeCampaignAsync(db, id, cancellationToken);
        var pledge = await db.Pledges.FirstOrDefaultAsync(p => p.CampaignId == id && p.Reference == code, cancellationToken);
        if (pledge is null)
        {
            return ReferenceUnknown;
        }

        var paid = (long)pledge.Paid + add;
        if (add == 0 || paid < 0 || paid > PledgeRules.GoalMax)
        {
            return Error.Validation("pledge.payment", "add");
        }

        pledge.Paid = (int)paid;
        if (add > 0)
        {
            await MarkSupportersAsync(db, [pledge.UserId], cancellationToken);
        }

        ForgetWhenPaid(pledge);
        await db.SaveChangesAsync(cancellationToken);
        await AuditAsync("pledge.paid", id, new { reference = code, add, paid }, staff, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return Payment(pledge);
    }

    public async Task<Result<PledgeImportInfo>> ImportPaymentsAsync(Guid id, IReadOnlyList<PledgeImportItem> lines, bool apply, StaffActor staff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(staff);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.PledgeCampaignAsync(db, id, cancellationToken);
        if (!await db.PledgeCampaigns.AnyAsync(c => c.Id == id, cancellationToken))
        {
            return Error.NotFound("pledge.campaign-not-found");
        }

        var codes = lines.Select(l => PledgeRules.ReadReference(l.Reference)).OfType<string>().Distinct().ToList();
        var keys = lines.Select(l => l.Key).Distinct().ToList();
        var pledges = await db.Pledges.Where(p => p.CampaignId == id && codes.Contains(p.Reference)).ToDictionaryAsync(p => p.Reference, cancellationToken);
        var done = (await db.PledgeBankLines.Where(b => b.CampaignId == id && keys.Contains(b.KeyHash)).Select(b => b.KeyHash).ToListAsync(cancellationToken)).ToHashSet();
        var now = clock.GetUtcNow();
        var statuses = new List<string>(lines.Count);
        var added = new List<object>();
        var members = new List<Guid?>();
        long euros = 0;
        foreach (var line in lines)
        {
            if (!done.Add(line.Key))
            {
                statuses.Add(PledgeImportStatuses.Already);
            }
            else if (PledgeRules.ReadReference(line.Reference) is not { } code || !pledges.TryGetValue(code, out var pledge))
            {
                statuses.Add(PledgeImportStatuses.Unknown);
            }
            else if (line.Euros < 1 || (long)pledge.Paid + line.Euros > PledgeRules.GoalMax)
            {
                return Error.Validation("pledge.payment", "lines");
            }
            else
            {
                pledge.Paid += line.Euros;
                members.Add(pledge.UserId);
                ForgetWhenPaid(pledge);
                euros += line.Euros;
                added.Add(new { reference = code, add = line.Euros, paid = pledge.Paid });
                statuses.Add(apply ? PledgeImportStatuses.Added : PledgeImportStatuses.New);
                db.PledgeBankLines.Add(new PledgeBankLine { Id = Ids.New(clock), CampaignId = id, KeyHash = line.Key, Reference = code, Euros = line.Euros, CreatedAt = now });
            }
        }

        if (apply && added.Count > 0)
        {
            await MarkSupportersAsync(db, members, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await AuditAsync("pledge.imported", id, new { lines = added }, staff, transaction, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            memo.Clear();
        }

        return new PledgeImportInfo(statuses, added.Count, euros);
    }

    /// <summary>
    /// Design 8.30.1 (owner, 2026-12-05): an administrator emails the ask to pay, with the code and the Paysera link, to every
    /// pledge that still has its address, is not paid in full, and got no such email in the last <see cref="PledgeRules.RemindEvery"/>.
    /// Allowed while the campaign is open or awaiting its outcome once what came in and what the pledges promise make the goal,
    /// and after a reached closing; again at each milestone and for those who have not paid. The first send while open is
    /// remembered: then new pledges' confirmations ask for the payment, the monthly emails go, and the campaign can close only
    /// reached. Answers how many went. A member's goes to the account's address. Audited with the number, never an address or a code.
    /// </summary>
    public async Task<Result<int>> SendPayLinkAsync(Guid id, StaffActor staff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(staff);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await IdentityLocks.PledgeCampaignAsync(db, id, cancellationToken);
        var campaign = await db.PledgeCampaigns.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (campaign is null)
        {
            return Error.NotFound("pledge.campaign-not-found");
        }

        var open = campaign.ClosedAt is null;
        if (!open && campaign.Outcome != CampaignOutcomes.Reached)
        {
            return Error.Conflict("pledge.not-reached");
        }

        if (!payments.IsConfigured)
        {
            return Error.Conflict("pledge.payment-unavailable");
        }

        if (open)
        {
            var info = await InfoAsync(db, campaign, cancellationToken);
            if (!PledgeRules.GoalReached(info.ReceivedTotal, info.Outstanding, campaign.Goal))
            {
                return Error.Conflict("pledge.goal-not-reached");
            }
        }

        var now = clock.GetUtcNow();

        // Open, every pledge has its address or account; closed reached, only those still kept (KeepUntil).
        var pledges = await db.Pledges
            .Where(p => p.CampaignId == id && (open || p.KeepUntil != null) && (p.Email != null || p.UserId != null))
            .ToListAsync(cancellationToken);
        var due = pledges.Where(p => PledgeRules.MayRemind(PledgeRules.Outstanding(p.Amount, p.Kind, p.Months, p.Paid), p.RemindedAt, now)).ToList();
        var messages = await PayLinkEmailsAsync(db, campaign, due, monthly: false, now, online: true, cancellationToken);
        if (open)
        {
            campaign.PayLinkSentAt ??= now;
        }

        if (messages.Count > 0)
        {
            await outbox.EnqueueManyAsync(messages, transaction.GetDbTransaction(), cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await AuditAsync("pledge.link-sent", id, new { sent = messages.Count }, staff, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return messages.Count;
    }

    /// <summary>
    /// The ask to pay for each of <paramref name="due"/> that has an address (a member's: the account's), marking
    /// each as sent <paramref name="now"/>. Shared by an administrator's send and the monthly emails (design 8.30.4).
    /// </summary>
    internal static async Task<List<OutboxMessage>> PayLinkEmailsAsync(
        IdentityDb db, PledgeCampaign campaign, IReadOnlyList<Pledge> due, bool monthly, DateTimeOffset now, bool online, CancellationToken ct)
    {
        var userIds = due.Where(p => p.UserId is not null).Select(p => p.UserId!.Value).ToList();
        var accounts = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Email, ct);
        var messages = new List<OutboxMessage>();
        foreach (var p in due)
        {
            var to = p.UserId is { } userId && accounts.TryGetValue(userId, out var account) ? account : p.Email;
            if (string.IsNullOrEmpty(to))
            {
                continue;
            }

            p.RemindedAt = now;
            messages.Add(OutboxMessage.Create(
                MessageKinds.PledgeReminderEmail,
                new PledgeReminderEmail(to, campaign.Title, p.Amount, p.Kind, p.Months, p.Reference, p.Paid, p.KeepUntil, PayPathFor(online, p.Reference), Monthly: monthly)));
        }

        return messages;
    }

    /// <summary>After a reached close, a pledge paid in full no longer needs its address or account (design 8.30.1).</summary>
    /// <summary>
    /// Design 8.25.10: a member whose pledge received money is a supporter from that day on, whatever happens to the pledge;
    /// the profile shows "Rėmėjas" only while the member ticks it. Called before <see cref="ForgetWhenPaid"/> unlinks the account.
    /// </summary>
    private async Task MarkSupportersAsync(IdentityDb db, IEnumerable<Guid?> userIds, CancellationToken ct)
    {
        var ids = userIds.OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var today = VilniusTime.Today(clock);
        await db.Profiles
            .Where(p => ids.Contains(p.UserId) && p.SupporterSince == null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.SupporterSince, today), ct);
    }

    private static void ForgetWhenPaid(Pledge pledge)
    {
        if (pledge.KeepUntil is not null && PledgeRules.Outstanding(pledge.Amount, pledge.Kind, pledge.Months, pledge.Paid) == 0)
        {
            Forget(pledge);
        }
    }

    private static void Forget(Pledge pledge)
    {
        pledge.Email = null;
        pledge.NormalizedEmail = null;
        pledge.UserId = null;
        pledge.KeepUntil = null;
    }

    /// <summary>
    /// An account is deleted (design 8.30.2): a pledge kept after a reached close stays without the account, for its payments;
    /// any other goes, and what was paid against it is added to its campaign's "Gauta be kodo", as when it is withdrawn.
    /// </summary>
    internal static async Task LeaveWithAccountAsync(IdentityDb db, Guid userId, DateOnly today, CancellationToken ct)
    {
        // A gift stays counted; only its link to the account goes.
        await db.PledgePayments.Where(p => p.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(p => p.UserId, (Guid?)null), ct);
        foreach (var pledge in await db.Pledges.Where(p => p.UserId == userId).ToListAsync(ct))
        {
            if (pledge.KeepUntil is not null)
            {
                Forget(pledge);
                continue;
            }

            if (pledge.Paid > 0 && await db.PledgeCampaigns.FirstOrDefaultAsync(c => c.Id == pledge.CampaignId, ct) is { } campaign)
            {
                campaign.Received = (int)Math.Min(int.MaxValue, (campaign.Received ?? 0) + (long)pledge.Paid);
                campaign.ReceivedOn ??= today;
            }

            db.Pledges.Remove(pledge);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>The daily clean-up (design 8.30.1): an address kept for reminders goes after its last day.</summary>
    internal static Task<int> ForgetExpiredAsync(IdentityDb db, DateOnly today, CancellationToken ct) =>
        db.Pledges.Where(p => p.KeepUntil != null && p.KeepUntil < today)
            .ExecuteUpdateAsync(u => u
                .SetProperty(p => p.Email, (string?)null)
                .SetProperty(p => p.NormalizedEmail, (string?)null)
                .SetProperty(p => p.UserId, (Guid?)null)
                .SetProperty(p => p.KeepUntil, (DateOnly?)null), ct);

    private static readonly Error ReferenceUnknown = Error.NotFound("pledge.reference");

    private static PledgePaymentInfo Payment(Pledge p) =>
        new(p.Reference, p.Amount, p.Kind, p.Months, PledgeRules.Counted(p.Amount, p.Kind, p.Months), p.Paid);

    /// <summary>The daily clean-up (design 8.30.2): a visitor's request is kept a day.</summary>
    internal static Task<int> DeleteOldRequestsAsync(IdentityDb db, DateTimeOffset now, CancellationToken ct) =>
        db.PledgeRequests.Where(r => r.CreatedAt < now - PledgeRules.RequestKept).ExecuteDeleteAsync(ct);

    private static Task<PledgeCampaign?> CurrentCampaignAsync(IdentityDb db, CancellationToken ct) =>
        db.PledgeCampaigns.AsNoTracking()
            .OrderBy(c => c.ClosedAt == null ? 0 : 1)
            .ThenByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>The campaign taking pledges today, if any.</summary>
    private async Task<PledgeCampaign?> OpenCampaignAsync(IdentityDb db, CancellationToken ct)
    {
        var today = VilniusTime.Today(clock);
        return await db.PledgeCampaigns.AsNoTracking().FirstOrDefaultAsync(c => c.ClosedAt == null && (c.LastDay == null || c.LastDay >= today), ct);
    }

    private async Task<PledgeCampaignInfo> InfoAsync(IdentityDb db, PledgeCampaign campaign, CancellationToken ct)
    {
        // The pledges are there while the campaign is open and, without addresses, once it closed reached.
        var pledges = await db.Pledges.AsNoTracking()
            .Where(p => p.CampaignId == campaign.Id)
            .Select(p => new { p.Amount, p.Kind, p.Months, p.Paid })
            .ToListAsync(ct);
        long sum = campaign.ClosedSum;
        var count = campaign.ClosedCount;
        if (campaign.ClosedAt is null)
        {
            sum = pledges.Sum(p => PledgeRules.Counted(p.Amount, p.Kind, p.Months));
            count = pledges.Count;
        }

        var receivedTotal = (campaign.Received ?? 0) + pledges.Sum(p => (long)p.Paid);
        var outstanding = pledges.Sum(p => PledgeRules.Outstanding(p.Amount, p.Kind, p.Months, p.Paid));
        var milestones = await db.PledgeMilestones.AsNoTracking()
            .Where(m => m.CampaignId == campaign.Id)
            .OrderBy(m => m.Amount)
            .Select(m => new { m.Amount, m.Text })
            .ToListAsync(ct);
        var scale = PledgeRules.Scale(campaign.Goal, milestones.Select(m => m.Amount));

        // What came in, then what the pledges still promise beyond it.
        var (receivedPercent, pledgedPercent) = PledgeRules.Bar(receivedTotal, outstanding, scale);
        return new PledgeCampaignInfo(
            campaign.Id, campaign.Title, campaign.Text, campaign.Goal, campaign.LastDay,
            PledgeRules.State(campaign.ClosedAt, campaign.LastDay, VilniusTime.Today(clock)), campaign.Outcome, sum, count,
            campaign.ClosedAt is { } closed ? VilniusTime.DateOf(closed) : null, campaign.Received, campaign.ReceivedOn,
            receivedTotal, outstanding, receivedPercent, pledgedPercent, PledgeRules.Mark(campaign.Goal, scale),
            milestones.Select(m => new PledgeMilestoneInfo(m.Amount, m.Text, PledgeRules.Mark(m.Amount, scale))).ToList())
        {
            PaysOnline = payments.IsConfigured,
            PayLinkSentOn = campaign.PayLinkSentAt is { } sent ? VilniusTime.DateOf(sent) : null,
            GoalReached = PledgeRules.GoalReached(receivedTotal, outstanding, campaign.Goal),
        };
    }

    private static List<(int Amount, string? Text)> Steps(PledgeCampaignDraft draft) =>
        (draft.Milestones ?? []).Select(m => (m.Amount, (string?)m.Text)).ToList();

    private void AddMilestones(IdentityDb db, Guid campaignId, PledgeCampaignDraft draft)
    {
        foreach (var step in draft.Milestones ?? [])
        {
            db.PledgeMilestones.Add(new PledgeMilestone { Id = Ids.New(clock), CampaignId = campaignId, Amount = step.Amount, Text = step.Text.Trim() });
        }
    }

    private static async Task<(string Email, string Normalized)?> AddressAsync(IdentityDb db, Guid userId, CancellationToken ct)
    {
        var row = await db.Profiles.AsNoTracking()
            .Where(p => p.UserId == userId)
            .Join(db.Users.AsNoTracking(), p => p.UserId, u => u.Id, (p, u) => new { u.Email, p.NormalizedEmail })
            .FirstOrDefaultAsync(ct);
        return row?.Email is null ? null : (row.Email, row.NormalizedEmail);
    }

    /// <summary>The address's pledge, new or changed; a change keeps its payment code and what was paid. Its payment code.</summary>
    /// <summary>
    /// A pledge's confirmation (design 8.30.4). Once the pay link went out while the campaign is open (8.30.1), it asks for
    /// the payment.
    /// </summary>
    private PledgeConfirmedEmail Confirmed(PledgeCampaign campaign, string to, int amount, string kind, int months, string reference, bool member) =>
        new(to, campaign.Title, amount, kind, months, PagePath, reference, Member: member, PayPath: PayPath(reference),
            GoalReached: campaign.PayLinkSentAt is not null);

    private async Task<string> ReplaceAsync(IdentityDb db, PledgeCampaign campaign, Guid? userId, string email, string normalized, NewPledge pledge, CancellationToken ct)
    {
        var campaignId = campaign.Id;
        var row = await db.Pledges.FirstOrDefaultAsync(p => p.CampaignId == campaignId && p.NormalizedEmail == normalized, ct);
        if (row is null)
        {
            var reference = PledgeRules.NewReference();
            while (await db.Pledges.AnyAsync(p => p.CampaignId == campaignId && p.Reference == reference, ct))
            {
                reference = PledgeRules.NewReference();
            }

            row = new Pledge { Id = Ids.New(clock), CampaignId = campaignId, Reference = reference };
            db.Pledges.Add(row);
        }

        row.UserId = userId;
        row.Email = email;
        row.NormalizedEmail = normalized;
        row.Amount = pledge.Amount;
        row.Kind = pledge.Kind;
        row.Months = PledgeRules.MonthsOf(pledge.Kind, pledge.Months);
        row.CreatedAt = clock.GetUtcNow();

        // The confirmation asks for the payment once the pay link went out (design 8.30.1): it counts as that email, so the
        // next send skips it for 14 days and the monthly emails count from it.
        row.RemindedAt = campaign.PayLinkSentAt is null ? null : row.CreatedAt;
        await db.SaveChangesAsync(ct);
        return row.Reference;
    }

    /// <summary>Withdraws the address's pledge; what was paid against it stays counted, as received without a code.</summary>
    private async Task DeletePledgeAsync(IdentityDb db, Guid campaignId, string normalized, CancellationToken ct)
    {
        var row = await db.Pledges.FirstOrDefaultAsync(p => p.CampaignId == campaignId && p.NormalizedEmail == normalized, ct);
        if (row is null)
        {
            return;
        }

        if (row.Paid > 0)
        {
            var campaign = await db.PledgeCampaigns.FirstAsync(c => c.Id == campaignId, ct);
            campaign.Received = (int)Math.Min(int.MaxValue, (campaign.Received ?? 0) + (long)row.Paid);
            campaign.ReceivedOn ??= VilniusTime.Today(clock);
        }

        db.Pledges.Remove(row);
        await db.SaveChangesAsync(ct);
    }

    private Task AuditAsync(string action, Guid campaignId, object details, StaffActor staff, IDbContextTransaction transaction, CancellationToken ct) =>
        audit.WriteAsync(
            new AuditEntry(action, staff.UserId, staff.Role, "pledge-campaign:" + campaignId, JsonSerializer.SerializeToElement(details, JsonSerializerOptions.Web), staff.IpHash),
            transaction.GetDbTransaction(),
            ct);

    private static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Field(string code) => code switch
    {
        "pledge.amount" => "amount",
        "pledge.kind" => "kind",
        _ => "months",
    };
}
