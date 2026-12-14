using System.Text.Json;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Lt2.Identity.Application.Pledges;

/// <summary>
/// Paying through Paysera (design 8.30.5). The button makes an order at Paysera for what is due and sends the payer to Paysera's
/// page; only what Paysera answers when the order is read back counts, read by the webhook or by the return page's status
/// poll. Nothing here keeps or logs a payer's name, address or network address.
/// </summary>
internal sealed partial class PledgeHandlers
{
    /// <summary>The page's "Sumokėti pažadą" card with the code after the <c>#</c>, when paying through Paysera is offered.</summary>
    private string? PayPath(string reference) => PayPathFor(payments.IsConfigured, reference);

    /// <summary>The same, where whether Paysera is offered is known otherwise (the worker's monthly emails).</summary>
    internal static string? PayPathFor(bool online, string reference) => online ? PagePath + "#" + reference : null;

    private static readonly Error PaidInFull = Error.Conflict("pledge.paid-in-full");
    private static readonly Error BadSignature = Error.Unauthorized("pledge.signature");

    public async Task<Result<string>> StartPaymentAsync(string? reference, int? euros, Guid? memberId, PaymentAddresses addresses, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        if (!payments.IsConfigured)
        {
            return PayseraProvider.Unavailable;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        string? code = null;
        Guid campaignId;
        int due;
        if (!string.IsNullOrWhiteSpace(reference))
        {
            // A code is unique in its campaign only: it is paid in the newest campaign, open or closed reached, that has it, so
            // a reached campaign's pledges can still be paid while the next one is open (design 8.30.1).
            code = PledgeRules.ReadReference(reference);
            var pledge = code is null ? null : await db.Pledges.AsNoTracking()
                .Where(p => p.Reference == code)
                .Join(
                    db.PledgeCampaigns.AsNoTracking().Where(c => c.ClosedAt == null || c.Outcome == CampaignOutcomes.Reached),
                    p => p.CampaignId,
                    c => c.Id,
                    (p, c) => new { Pledge = p, c.CreatedAt })
                .OrderByDescending(x => x.CreatedAt)
                .Select(x => x.Pledge)
                .FirstOrDefaultAsync(cancellationToken);
            if (pledge is null)
            {
                return ReferenceUnknown;
            }

            due = PaymentRules.PayNow(pledge.Amount, pledge.Kind, pledge.Months, pledge.Paid);
            if (due == 0)
            {
                return PaidInFull;
            }

            campaignId = pledge.CampaignId;
        }
        else if (euros is { } gift && PaymentRules.IsGift(gift))
        {
            var campaign = await CurrentCampaignAsync(db, cancellationToken);
            if (campaign is null || campaign.Outcome == CampaignOutcomes.NotReached)
            {
                return NotOpen;
            }

            due = gift;
            campaignId = campaign.Id;
        }
        else
        {
            return Error.Validation("pledge.gift", "euros");
        }

        var paymentReference = PaymentRules.NewReference();
        var cents = PaymentRules.Cents(due);
        var payer = PaymentPayer.None;
        if (memberId is { } member)
        {
            var account = await db.Users.AsNoTracking().Where(u => u.Id == member).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken);
            var name = await db.Profiles.AsNoTracking().Where(p => p.UserId == member).Select(p => p.DisplayName).FirstOrDefaultAsync(cancellationToken);
            payer = new PaymentPayer(name, account);
        }

        // Back from Paysera, the page says whether this payment was counted (design 8.30.5).
        var back = addresses with { Success = addresses.Success + "=" + Uri.EscapeDataString(paymentReference) };
        var made = await payments.CreateAsync(paymentReference, cents, back, payer, cancellationToken);
        if (!made.IsSuccess)
        {
            return made.Error!;
        }

        db.PledgePayments.Add(new PledgePayment
        {
            Id = Ids.New(clock),
            CampaignId = campaignId,
            PaymentReference = paymentReference,
            OrderId = made.Value!.OrderId,
            Reference = code,
            UserId = code is null ? memberId : null,
            Cents = cents,
            CreatedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return made.Value.PaymentUrl;
    }

    public async Task<Result<Unit>> PaymentCallbackAsync(string? callbackId, byte[] body, string? signature, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!payments.IsConfigured || !PaymentRules.SignatureMatches(body, payments.WebhookSecret, signature))
        {
            logger.LogWarning("A payment callback without a valid signature was refused");
            return BadSignature;
        }

        var callback = string.IsNullOrWhiteSpace(callbackId) ? null : callbackId.Trim();
        if (callback is { Length: > 128 })
        {
            callback = null;
        }

        var (ids, references) = Named(body);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (callback is not null && await db.PaymentCallbacks.AnyAsync(c => c.Id == callback, cancellationToken))
        {
            return Result.Ok();
        }

        var orders = await db.PledgePayments.AsNoTracking()
            .Where(p => ids.Contains(p.OrderId) || references.Contains(p.PaymentReference))
            .Select(p => new { p.Id, p.OrderId, p.PaymentReference })
            .ToListAsync(cancellationToken);

        // Paysera's own answer, not the webhook's body, says what was paid: a forged or stale body can count nothing.
        var paid = new List<(Guid Id, long Cents)>();
        foreach (var order in orders)
        {
            var read = await payments.OrderAsync(order.OrderId, cancellationToken);
            if (!read.IsSuccess)
            {
                return read.Error!;
            }

            if (read.Value!.Reference != order.PaymentReference)
            {
                logger.LogError("Paysera's order does not carry the reference this site gave it; nothing counted");
                continue;
            }

            paid.Add((order.Id, read.Value.AmountPaid));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var counted = false;
        foreach (var (id, cents) in paid)
        {
            counted |= await CountAsync(db, id, cents, transaction, cancellationToken);
        }

        // Only a callback that counted something is kept: one that named none of our orders, or whose orders Paysera did not yet
        // report paid, can still count when Paysera sends it again.
        if (callback is not null && counted)
        {
            db.PaymentCallbacks.Add(new PaymentCallback { Id = callback, ReceivedAt = clock.GetUtcNow() });
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return Result.Ok();
    }

    /// <summary>
    /// Counts what Paysera reports paid on one payment beyond what was counted before: whole euros (half up, on the running total,
    /// so the cents never drift) to its pledge, or to "Gauta be pažado" when it has no code or its pledge is gone. Audited. Whether
    /// anything was counted.
    /// </summary>
    private async Task<bool> CountAsync(IdentityDb db, Guid paymentId, long cents, IDbContextTransaction transaction, CancellationToken ct)
    {
        var campaignId = await db.PledgePayments.Where(p => p.Id == paymentId).Select(p => p.CampaignId).FirstAsync(ct);
        await IdentityLocks.PledgeCampaignAsync(db, campaignId, ct);
        var payment = await db.PledgePayments.FirstAsync(p => p.Id == paymentId, ct);
        if (cents <= payment.PaidCents)
        {
            return false;
        }

        var euros = PaymentRules.Euros(cents) - PaymentRules.Euros(payment.PaidCents);
        payment.PaidCents = cents;
        payment.PaidAt = clock.GetUtcNow();
        var pledge = payment.Reference is null ? null
            : await db.Pledges.FirstOrDefaultAsync(p => p.CampaignId == campaignId && p.Reference == payment.Reference, ct);
        if (euros > 0 && pledge is not null)
        {
            pledge.Paid = (int)Math.Min(PledgeRules.GoalMax, (long)pledge.Paid + euros);
            await MarkSupportersAsync(db, [pledge.UserId], ct);
            ForgetWhenPaid(pledge);
        }
        else if (euros > 0)
        {
            await MarkSupportersAsync(db, [payment.UserId], ct);
            var campaign = await db.PledgeCampaigns.FirstAsync(c => c.Id == campaignId, ct);
            AddReceived(db, campaign, euros, PledgeReceivedSources.Paysera);
        }

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(
            new AuditEntry("pledge.paid-online", null, "paysera", "pledge-campaign:" + campaignId,
                JsonSerializer.SerializeToElement(new { payment = payment.PaymentReference, reference = pledge?.Reference, add = euros }, JsonSerializerOptions.Web)),
            transaction.GetDbTransaction(),
            ct);
        return true;
    }

    /// <summary>
    /// Whether the payment was counted. Back from Paysera (design 8.30.5), a payment not counted yet is read back from Paysera, as
    /// the webhook reads it, at most once in <see cref="PaymentRules.ReadBackEvery"/> per payment, and what Paysera answers paid is
    /// counted: a webhook that never came, or came before Paysera knew of the payment, does not leave it uncounted.
    /// </summary>
    public async Task<bool?> PaymentReceivedAsync(string paymentReference, CancellationToken cancellationToken)
    {
        if (paymentReference.Length > 64)
        {
            return null;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var payment = await db.PledgePayments.AsNoTracking().Where(p => p.PaymentReference == paymentReference)
            .Select(p => new { p.Id, p.OrderId, p.PaymentReference, p.PaidCents }).FirstOrDefaultAsync(cancellationToken);
        if (payment is null)
        {
            return null;
        }

        if (payment.PaidCents > 0)
        {
            return true;
        }

        if (!payments.IsConfigured || !readBacks.MayReadBack(payment.PaymentReference, clock.GetUtcNow()))
        {
            return false;
        }

        var read = await payments.OrderAsync(payment.OrderId, cancellationToken);
        if (!read.IsSuccess || read.Value!.AmountPaid <= 0)
        {
            return false;
        }

        if (read.Value.Reference != payment.PaymentReference)
        {
            logger.LogError("Paysera's order does not carry the reference this site gave it; nothing counted");
            return false;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CountAsync(db, payment.Id, read.Value.AmountPaid, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        memo.Clear();
        return true;
    }

    public async Task<bool?> SupporterShownAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Profiles.AsNoTracking().Where(p => p.UserId == userId && p.SupporterSince != null)
            .Select(p => (bool?)p.SupporterShown).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<Result<Unit>> SetSupporterAsync(Guid userId, bool shown, string? ipHash, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var profile = await db.Profiles.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is null || (shown && profile.SupporterSince is null))
        {
            return Error.Conflict("supporter.none") with { Field = "supporterShown" };
        }

        if (profile.SupporterShown != shown)
        {
            profile.SupporterShown = shown;
            await db.SaveChangesAsync(cancellationToken);
            await audit.WriteAsync(
                new AuditEntry(shown ? "profile.supporter-on" : "profile.supporter-off", userId, Roles.Member, userId.ToString(), null, ipHash),
                transaction.GetDbTransaction(),
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    /// <summary>Whether the member's support without a pledge was paid on the current open campaign (the strip, design 8.30.3).</summary>
    public async Task<bool> GaveAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var campaign = await CurrentCampaignAsync(db, cancellationToken);
        return campaign is { ClosedAt: null }
            && await db.PledgePayments.AnyAsync(p => p.CampaignId == campaign.Id && p.UserId == userId && p.PaidCents > 0, cancellationToken);
    }

    /// <summary>
    /// The order identifiers and references a webhook's body names, at any depth up to 4: Paysera's own <c>order.paysera_order_id</c>
    /// and <c>order.merchant_order_id</c> (our reference), and also <c>id</c>, <c>order_id</c> and <c>reference</c>.
    /// </summary>
    internal static (List<string> Ids, List<string> References) Named(byte[] body)
    {
        var ids = new List<string>();
        var references = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
            Walk(document.RootElement, 0);
        }
        catch (JsonException)
        {
            // A body that is not JSON names nothing.
        }

        return (ids.Distinct().Take(20).ToList(), references.Distinct().Take(20).ToList());

        void Walk(JsonElement element, int depth)
        {
            if (depth > 4 || element.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var property in element.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { Length: > 0 and <= 64 } value)
                {
                    if (property.NameEquals("id") || property.NameEquals("order_id") || property.NameEquals("paysera_order_id"))
                    {
                        ids.Add(value);
                    }
                    else if (property.NameEquals("reference") || property.NameEquals("merchant_order_id"))
                    {
                        references.Add(value);
                    }
                }
                else
                {
                    Walk(property.Value, depth + 1);
                }
            }
        }
    }

    /// <summary>The daily clean-up: a payment nothing was paid on is kept <see cref="PaymentRules.UnpaidKept"/> after it was started.</summary>
    internal static Task<int> DeleteUnpaidPaymentsAsync(IdentityDb db, DateTimeOffset now, CancellationToken ct) =>
        db.PledgePayments.Where(p => p.PaidCents == 0 && p.CreatedAt < now - PaymentRules.UnpaidKept).ExecuteDeleteAsync(ct);

    /// <summary>The daily clean-up: a handled callback's identifier is kept <see cref="PaymentRules.CallbacksKept"/>.</summary>
    internal static Task<int> DeleteOldCallbacksAsync(IdentityDb db, DateTimeOffset now, CancellationToken ct) =>
        db.PaymentCallbacks.Where(c => c.ReceivedAt < now - PaymentRules.CallbacksKept).ExecuteDeleteAsync(ct);
}
