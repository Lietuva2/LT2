using FluentValidation;
using Lt2.Api.Contracts.Auth;
using Microsoft.Extensions.Localization;

namespace Lt2.Api.Contracts.Pledges;

// Design 8.30: pledges towards a goal. Kinds: once | monthly (PledgeKinds). States: open | awaiting | closed (CampaignStates).
// Outcomes: reached | not-reached (CampaignOutcomes). Nothing here ever carries a pledger's address or one pledge of another.

/// <summary>
/// The campaign and its totals: <c>Sum</c> counts a monthly pledge times its months; <c>Received</c> is what came in without a
/// payment code (entered by the administrators, on <c>ReceivedOn</c>); <c>ReceivedTotal</c> adds what was paid against the
/// codes; <c>Outstanding</c> is what the pledges still promise beyond what they paid. <c>ReceivedPercent</c> and
/// <c>PledgedPercent</c> are the bar's two parts, together at most 100.
/// <c>LastDay</c> null: pledges are taken until the campaign is closed. <c>Mine</c> is the signed-in member's own pledge on a campaign still taking pledges; null for a visitor.
/// <c>PayLinkSentOn</c>: the day the ask to pay first went out while open (design 8.30.1); <c>GoalReached</c>: what came in and
/// what the pledges promise make the goal. <c>Gave</c>: the signed-in member's support without a pledge was paid on this
/// campaign (hides the strip, as a pledge does).
/// </summary>
public sealed record PledgeCampaignResponse(
    Guid Id, string Title, string Text, int Goal, DateOnly? LastDay, string State, string? Outcome,
    long Sum, int Count, int ReceivedPercent, int PledgedPercent, DateOnly? ClosedOn, int? Received, DateOnly? ReceivedOn,
    MyPledgeResponse? Mine, int GoalPercent, IReadOnlyList<PledgeMilestoneResponse> Milestones, long ReceivedTotal, long Outstanding,
    bool PaysOnline = false, DateOnly? PayLinkSentOn = null, bool GoalReached = false, bool Gave = false,
    bool? PaymentReceived = null, bool OfferSupporter = false)
{
    /// <summary>With <see cref="OfferSupporter"/>: whether the member shows "Rėmėjas" now (the page's box is ticked).</summary>
    public bool SupporterShown { get; init; }

    /// <summary>The estimate (design 8.30.1): what it is for and a note about the whole, null when not written.</summary>
    public string? EstimateTitle { get; init; }

    public string? EstimateNote { get; init; }

    /// <summary>The estimate's costs, the largest whole sum first; empty when the campaign has no estimate.</summary>
    public IReadOnlyList<PledgeCostResponse> Costs { get; init; } = [];

    /// <summary>"Gauta be pažado" entry by entry, newest first; only on the administrators' list.</summary>
    public IReadOnlyList<PledgeReceivedEntryResponse> ReceivedEntries { get; init; } = [];
}

/// <summary>
/// A campaign's milestone (design 8.30.1): the sum, what it makes possible, and where it sits on the bar in whole percent. The
/// bar stands for the goal, or for the highest milestone when one lies beyond it (<c>GoalPercent</c> is then under 100).
/// </summary>
public sealed record PledgeMilestoneResponse(int Amount, string Text, int Percent);

/// <summary>A milestone as an administrator writes it.</summary>
public sealed record PledgeMilestoneRequest
{
    public int Amount { get; init; }

    public string Text { get; init; } = "";
}

/// <summary>
/// A cost of the campaign's estimate (design 8.30.1): whole euros, once or each month (<c>PledgeKinds</c>) for <c>Months</c>
/// months, <c>Total</c>, its whole sum, and <c>Milestone</c>, the sum of the campaign's milestone it belongs to, if any.
/// </summary>
public sealed record PledgeCostResponse(string Name, string? Note, int Amount, string Kind, int Months, long Total, int? Milestone = null);

/// <summary>A cost as an administrator writes it.</summary>
public sealed record PledgeCostRequest
{
    public string Name { get; init; } = "";

    /// <summary>What the cost is and how it was reckoned; optional.</summary>
    public string? Note { get; init; }

    public int Amount { get; init; }

    public string Kind { get; init; } = PledgeKinds.Once;

    /// <summary>The months of a monthly cost (1 to 24).</summary>
    public int? Months { get; init; }

    /// <summary>The sum of the campaign's milestone the cost belongs to; optional.</summary>
    public int? Milestone { get; init; }
}

/// <summary>A member's own pledge: whole euros, once or each month for <c>Months</c> months.</summary>
public sealed record MyPledgeResponse(int Amount, string Kind, int Months, string Reference, int Paid, int PayNow = 0);

/// <summary>
/// A campaign before the current one, closed reached, whose pledges can still be withdrawn (design 8.30.2): with the signed-in
/// member's own pledge, or, for a visitor, <c>Mine</c> null (that some pledge is still kept there, never whose).
/// </summary>
public sealed record EarlierPledgeResponse(Guid CampaignId, string Title, DateOnly ClosedOn, MyPledgeResponse? Mine);

/// <summary>A member's withdrawal from <c>CampaignId</c>, which is always named: withdrawing cannot be undone (design 8.30.6).</summary>
public sealed record PledgeWithdrawRequest
{
    public Guid? CampaignId { get; init; }
}

/// <summary>
/// A payment through Paysera (design 8.30.5): with <c>Reference</c>, what that pledge asks for now; without, <c>Euros</c> as support
/// without a pledge. Anyone may start one; nothing is counted until Paysera confirms it.
/// </summary>
/// <summary>"Rodyti ženklą „Rėmėjas“" ticked (<c>true</c>) or unticked on the page (design 8.25.10).</summary>
public sealed record PledgeSupporterRequest
{
    public bool Shown { get; init; }
}

public sealed record PledgePayRequest
{
    public string? Reference { get; init; }

    public int? Euros { get; init; }
}

/// <summary>Paysera's page to send the payer to.</summary>
public sealed record PledgePayResponse(string PaymentUrl);

/// <summary>A visitor's pledge counted: its payment code, for the transfer's purpose; null when the code withdrew a pledge.</summary>
public sealed record PledgeConfirmedResponse(string? Reference);

/// <summary>How many reminders went (design 8.30.1).</summary>
/// <summary>How many asks to pay went (design 8.30.1).</summary>
public sealed record PledgePayLinkResponse(int Sent);

/// <summary>
/// A pledge, or a request for one. A member's is applied at once (the address is the account's; <c>Email</c> is ignored). A
/// visitor's emails a code to <c>Email</c> and carries the solved bot check (design 6.4); <c>Withdraw</c> asks for the code that
/// withdraws the address's pledge instead. <c>CampaignId</c> is the campaign meant: a withdrawal always names it, a pledge means
/// the current one when it names none and is refused when the one named is no longer open.
/// </summary>
public sealed record PledgeRequest
{
    public string? Email { get; init; }

    public int Amount { get; init; }

    public string Kind { get; init; } = PledgeKinds.Once;

    /// <summary>The months of a monthly pledge (1 to 24).</summary>
    public int? Months { get; init; }

    public bool Withdraw { get; init; }

    public Guid? CampaignId { get; init; }

    public string? BotCheck { get; init; }
}

/// <summary>A visitor's code, typed with the address it went to.</summary>
public sealed record PledgeConfirmRequest
{
    public string Email { get; init; } = "";

    public string Code { get; init; } = "";
}

/// <summary>An administrator's campaign (design 8.30.1).</summary>
public sealed record PledgeCampaignRequest
{
    public string Title { get; init; } = "";

    public string Text { get; init; } = "";

    public int Goal { get; init; }

    /// <summary>The last day pledges are taken, <c>yyyy-MM-dd</c> (Vilnius); none: until the campaign is closed.</summary>
    public DateOnly? LastDay { get; init; }

    /// <summary>Up to five steps, each a sum and what it makes possible; the goal stays the sum the outcome is decided by.</summary>
    public IReadOnlyList<PledgeMilestoneRequest> Milestones { get; init; } = [];

    /// <summary>What the estimate is for ("Pirmųjų veiklos metų sąmata"); without it the page says only "Sąmata".</summary>
    public string? EstimateTitle { get; init; }

    /// <summary>What to know about the whole estimate; optional.</summary>
    public string? EstimateNote { get; init; }

    /// <summary>Up to 40 costs the money is needed for; without any the page shows no estimate.</summary>
    public IReadOnlyList<PledgeCostRequest> Costs { get; init; } = [];
}

/// <summary>Closing a campaign: the outcome every pledger is emailed (reached: with the Paysera link, design 8.30.4).</summary>
public sealed record PledgeCloseRequest
{
    public string Outcome { get; init; } = "";
}

/// <summary>
/// An entry of "Gauta be pažado" (design 8.30.1): whole euros that came in without a pledge (a transfer, cash), negative to correct
/// a mistake, and what it was. It adds to what was received before.
/// </summary>
public sealed record PledgeReceivedRequest
{
    public int Euros { get; init; }

    public string Note { get; init; } = "";
}

/// <summary>An entry of "Gauta be pažado": the day, the euros, where it came from (<c>PledgeReceivedSources</c>) and an administrator's description.</summary>
public sealed record PledgeReceivedEntryResponse(DateOnly Day, int Euros, string Source, string? Note);

public sealed record PledgeCampaignCreatedResponse(Guid Id);

public static class PledgeLimits
{
    public const int TitleMaxLength = 120;
    public const int TextMaxLength = 4000;
    public const int GoalMax = 1_000_000;
    public const int AmountMax = 10_000;
    public const int MonthsMax = 24;
    public const int MilestonesMax = 5;
    public const int MilestoneTextMaxLength = 120;
    public const int CostsMax = 40;
    public const int CostNameMaxLength = 120;
    public const int CostNoteMaxLength = 300;
    public const int EstimateTitleMaxLength = 120;
    public const int EstimateNoteMaxLength = 600;
    public const int ReceivedNoteMax = 200;

    /// <summary>The amounts the form offers first; any whole sum up to <see cref="AmountMax"/> may be typed.</summary>
    public static readonly IReadOnlyList<int> Suggested = [5, 10, 20, 50, 100];

    /// <summary>The months the form offers for a monthly pledge, 12 first.</summary>
    public static readonly IReadOnlyList<int> MonthChoices = [12, 6, 3, 24];
}

public static class PledgeRoutes
{
    /// <summary>The campaign's public page (design 8.30.3).</summary>
    public const string Page = "/parama";

    /// <summary>The administrators' page.</summary>
    public const string AdminPage = "/administravimas/parama";

    public const string Campaign = ApiRoutes.Prefix + "/pledges/campaign";
    public const string Pledge = ApiRoutes.Prefix + "/pledges";
    public const string Confirm = ApiRoutes.Prefix + "/pledges/confirm";
    public const string Withdraw = ApiRoutes.Prefix + "/pledges/withdraw";

    /// <summary>The campaigns before the current one whose pledges can still be withdrawn (design 8.30.2).</summary>
    public const string Earlier = ApiRoutes.Prefix + "/pledges/earlier";

    /// <summary>A member who has supported switches "Rėmėjas" on their public profile on or off, from the page (design 8.25.10).</summary>
    public const string Supporter = ApiRoutes.Prefix + "/pledges/supporter";

    /// <summary>Starts a payment through Paysera (design 8.30.5).</summary>
    public const string Pay = ApiRoutes.Prefix + "/pledges/pay";

    /// <summary>Paysera's webhook: mapped outside the API group's antiforgery and Origin filter, signed instead.</summary>
    public const string PayseraWebhook = ApiRoutes.Prefix + "/pledges/paysera";

    /// <summary>
    /// Where Paysera sends the payer back after paying (with the payment's own reference, <c>?apmoketa=LT2P-…</c>, so the page can
    /// say whether it was counted: the reference names no one and grants nothing), and after a payment that did not go through.
    /// </summary>
    public const string Paid = Page + "?apmoketa";

    /// <summary>The campaign, with whether the payment <paramref name="paymentReference"/> came in (the page Paysera sends back to).</summary>
    public static string CampaignWithPayment(string paymentReference) => Campaign + "?payment=" + Uri.EscapeDataString(paymentReference);

    public const string PayFailed = Page + "?nepavyko";

    /// <summary>A pledge's code for the page's "Sumokėti pažadą" card, after the <c>#</c> (codes never go in an address's path or query).</summary>
    public static string PayWithCode(string reference) => Page + "#" + reference;

    /// <summary>The page with its forms open ("Prisidėti" elsewhere on the site).</summary>
    public const string Join = Page + "?prisideti#pledge-form-sheet";

    public const string AdminCampaigns = ApiRoutes.Prefix + "/admin/pledges/campaigns";
    public const string AdminCampaign = AdminCampaigns + "/{id:guid}";
    public const string AdminClose = AdminCampaigns + "/{id:guid}/close";
    public const string AdminReceived = AdminCampaigns + "/{id:guid}/received";

    public static string AdminCampaignOf(Guid id) => $"{AdminCampaigns}/{id}";

    public static string AdminCloseOf(Guid id) => $"{AdminCampaigns}/{id}/close";

    public static string AdminReceivedOf(Guid id) => $"{AdminCampaigns}/{id}/received";

    public const string AdminPayLink = AdminCampaigns + "/{id:guid}/pay-link";

    public static string AdminPayLinkOf(Guid id) => $"{AdminCampaigns}/{id}/pay-link";
}

/// <summary>Design 8.30: the campaign (anyone), pledging (a member or a visitor), and the administrators' campaigns.</summary>
public interface IPledgeApi
{
    /// <summary>The campaign not yet closed, or else the one closed last; 404 when there has never been one.</summary>
    Task<ApiResult<PledgeCampaignResponse>> CampaignAsync(CancellationToken cancellationToken = default);

    /// <summary>The same, with <see cref="PledgeCampaignResponse.PaymentReceived"/> for one payment's reference (null: no such payment).</summary>
    Task<ApiResult<PledgeCampaignResponse>> CampaignAsync(string? paymentReference, CancellationToken cancellationToken = default);

    Task<ApiResult> PledgeAsync(PledgeRequest request, CancellationToken cancellationToken = default);

    Task<ApiResult<PledgeConfirmedResponse>> ConfirmAsync(PledgeConfirmRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// The campaigns before the current one, closed reached, whose pledges can still be withdrawn, the last closed first: a
    /// member's own, or for a visitor every one that still keeps a pledge.
    /// </summary>
    Task<ApiResult<IReadOnlyList<EarlierPledgeResponse>>> EarlierAsync(CancellationToken cancellationToken = default);

    /// <summary>A member withdraws their pledge, from the current campaign unless the request names an earlier one.</summary>
    Task<ApiResult> WithdrawAsync(PledgeWithdrawRequest request, CancellationToken cancellationToken = default);

    /// <summary>A member who has supported switches "Rėmėjas" on or off (design 8.25.10); switching on is 409 <c>supporter.none</c> for anyone else.</summary>
    Task<ApiResult> SetSupporterAsync(PledgeSupporterRequest request, CancellationToken cancellationToken = default);

    Task<ApiResult<IReadOnlyList<PledgeCampaignResponse>>> CampaignsAsync(CancellationToken cancellationToken = default);

    Task<ApiResult<PledgeCampaignCreatedResponse>> OpenAsync(PledgeCampaignRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IPledgeApi>();

    Task<ApiResult> EditAsync(Guid id, PledgeCampaignRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IPledgeApi>();

    Task<ApiResult> CloseAsync(Guid id, PledgeCloseRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IPledgeApi>();

    /// <summary>Adds an entry to "Gauta be pažado" (administrators).</summary>
    Task<ApiResult> AddReceivedAsync(Guid id, PledgeReceivedRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IPledgeApi>();

    /// <summary>
    /// Emails the ask to pay, with the code and the Paysera link, to every pledge not paid in full (administrators; at most once
    /// in 14 days each), once the goal is reached while open, or after a reached closing (design 8.30.1).
    /// </summary>
    Task<ApiResult<PledgePayLinkResponse>> SendPayLinkAsync(Guid id, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IPledgeApi>();

    /// <summary>Starts a payment through Paysera (anyone); answers the address of Paysera's page.</summary>
    Task<ApiResult<PledgePayResponse>> PayAsync(PledgePayRequest request, CancellationToken cancellationToken = default);
}

public sealed class PledgePayRequestValidator : AbstractValidator<PledgePayRequest>
{
    public PledgePayRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.Reference).MaximumLength(32).WithMessage(l["Pledge.Reference"]);
        RuleFor(x => x.Euros).Must(e => e is >= 1 and <= PledgeLimits.AmountMax).When(x => string.IsNullOrWhiteSpace(x.Reference)).WithMessage(l["Pledge.Amount"]);
    }
}

public sealed class PledgeWithdrawRequestValidator : AbstractValidator<PledgeWithdrawRequest>
{
    public PledgeWithdrawRequestValidator(IStringLocalizer<ValidationMessages> l) =>
        RuleFor(x => x.CampaignId).NotNull().WithMessage(l["Pledge.WithdrawCampaign"]);
}

public sealed class PledgeRequestValidator : AbstractValidator<PledgeRequest>
{
    public PledgeRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.CampaignId).NotNull().When(x => x.Withdraw).WithMessage(l["Pledge.WithdrawCampaign"]);
        When(x => !x.Withdraw, () =>
        {
            RuleFor(x => x.Amount).InclusiveBetween(1, PledgeLimits.AmountMax).WithMessage(l["Pledge.Amount"]);
            RuleFor(x => x.Kind).Must(k => PledgeKinds.All.Contains(k)).WithMessage(l["Pledge.Kind"]);
            RuleFor(x => x.Months).Must(m => m is >= 1 and <= PledgeLimits.MonthsMax).When(x => x.Kind == PledgeKinds.Monthly).WithMessage(l["Pledge.Months"]);
        });
    }
}

public sealed class PledgeConfirmRequestValidator : AbstractValidator<PledgeConfirmRequest>
{
    public PledgeConfirmRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.Email).ValidEmail(l);
        RuleFor(x => x.Code).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(l["Code.Required"])
            .Matches("^[0-9]{6}$").WithMessage(l["Code.Format"]);
    }
}

public sealed class PledgeCampaignRequestValidator : AbstractValidator<PledgeCampaignRequest>
{
    public PledgeCampaignRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.Title).Must(t => !string.IsNullOrWhiteSpace(t) && t.Trim().Length <= PledgeLimits.TitleMaxLength).WithMessage(l["Pledge.Campaign.Title"]);
        RuleFor(x => x.Text).Must(t => !string.IsNullOrWhiteSpace(t) && t.Trim().Length <= PledgeLimits.TextMaxLength).WithMessage(l["Pledge.Campaign.Text"]);
        RuleFor(x => x.Goal).InclusiveBetween(1, PledgeLimits.GoalMax).WithMessage(l["Pledge.Campaign.Goal"]);
        RuleFor(x => x.Milestones)
            .Must(m => m is null || (m.Count <= PledgeLimits.MilestonesMax
                && m.All(s => s is not null && s.Amount is >= 1 and <= PledgeLimits.GoalMax && !string.IsNullOrWhiteSpace(s.Text) && s.Text.Trim().Length <= PledgeLimits.MilestoneTextMaxLength)
                && m.Select(s => s.Amount).Distinct().Count() == m.Count))
            .WithMessage(l["Pledge.Milestones"]);
        RuleFor(x => x.EstimateTitle).Must(t => (t ?? "").Trim().Length <= PledgeLimits.EstimateTitleMaxLength).WithMessage(l["Pledge.EstimateTitle"]);
        RuleFor(x => x.EstimateNote).Must(t => (t ?? "").Trim().Length <= PledgeLimits.EstimateNoteMaxLength).WithMessage(l["Pledge.EstimateNote"]);
        RuleFor(x => x.Costs).Must(c => c is null || (c.Count <= PledgeLimits.CostsMax && c.All(IsCost))).WithMessage(l["Pledge.Costs"]);
        RuleFor(x => x.Costs).Must((request, costs) => !(costs ?? []).Select(c => c?.Milestone).OfType<int>()
                .Except((request.Milestones ?? []).Where(m => m is not null).Select(m => m.Amount)).Any())
            .WithMessage(l["Pledge.CostMilestone"]);
    }

    private static bool IsCost(PledgeCostRequest? cost) =>
        cost is not null
        && (cost.Name ?? "").Trim().Length is >= 1 and <= PledgeLimits.CostNameMaxLength
        && (cost.Note ?? "").Trim().Length <= PledgeLimits.CostNoteMaxLength
        && cost.Amount is >= 1 and <= PledgeLimits.GoalMax
        && PledgeKinds.All.Contains(cost.Kind)
        && (cost.Kind != PledgeKinds.Monthly || cost.Months is >= 1 and <= PledgeLimits.MonthsMax);
}

public sealed class PledgeReceivedRequestValidator : AbstractValidator<PledgeReceivedRequest>
{
    public PledgeReceivedRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.Euros).NotEqual(0).InclusiveBetween(-PledgeLimits.GoalMax, PledgeLimits.GoalMax).WithMessage(l["Pledge.Payment"]);
        RuleFor(x => x.Note).Must(n => !string.IsNullOrWhiteSpace(n)).MaximumLength(PledgeLimits.ReceivedNoteMax).WithMessage(l["Pledge.ReceivedNote"]);
    }
}

public sealed class PledgeCloseRequestValidator : AbstractValidator<PledgeCloseRequest>
{
    public PledgeCloseRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.Outcome).Must(o => CampaignOutcomes.All.Contains(o)).WithMessage(l["Pledge.Outcome"]);
    }
}
