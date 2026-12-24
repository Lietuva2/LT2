using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Digests;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

internal static class DigestMapping
{
    public static DigestRunResponse Map(DigestRunInfo r) => new(
        r.Id, r.Kind, r.RunDate, r.SittingDate, r.CreatedAt, r.Status, r.MpCount, r.Items.Select(Map).ToList(), r.SentCount, r.SentAt, r.Statement);

    public static DigestReviewRunResponse Map(DigestReview r) => new(
        r.Id, r.Kind, r.RunDate, r.SittingDate, r.PreparedAt, r.DueAt, r.Status, r.MpCount, r.SentAt, r.ApprovedAt, r.Statement,
        r.Items.Select(i => new DigestReviewItemResponse(
            i.RecordId, i.BillNumber, i.BillTitle, i.Stage, i.PlannedDate, i.For, i.ForOlderThan30Days, i.Against, i.AgainstOlderThan30Days,
            i.SurgeSharePercent, i.SurgeWindowHours, i.Held, i.Gone,
            i.Reasons.Select(x => new DigestReviewReasonResponse(x.Id, x.Side, x.Text, x.Endorsements, x.Replacement) { Proposals = Map(x.Proposals) }).ToList(),
            DigestReasonCount.Shown(i.ForReasonCount, i.Reasons.Count(x => x.Side == Sides.For)),
            DigestReasonCount.Shown(i.AgainstReasonCount, i.Reasons.Count(x => x.Side == Sides.Against)),
            Map(i.Organisations))
            {
                ForConfirmed = i.ForConfirmed,
                AgainstConfirmed = i.AgainstConfirmed,
                Proposals = Map(i.Proposals),
                Leaves = i.Leaves,
            }).ToList());

    public static IntroductionLetterResponse Public(IntroductionVersion v) => new(v.Version, v.Subject, v.Text, v.SignerName, v.SignerRole, v.SentAt);

    public static IntroductionVersionResponse Map(IntroductionVersion v) => new(v.Version, v.Subject, v.Text, v.SignerName, v.SignerRole, v.WrittenAt, v.SentAt);

    public static DigestItemResponse Map(DigestItemInfo i) => new(
        i.BillNumber, i.BillTitle, i.Stage, i.PlannedDate, i.For, i.ForOlderThan30Days, i.Against, i.AgainstOlderThan30Days,
        i.SurgeSharePercent, i.SurgeWindowHours,
        i.Reasons.Select(x => new DigestReasonResponse(x.Side, x.Text, x.Endorsements) { Proposals = Map(x.Proposals) }).ToList(),
        DigestReasonCount.Shown(i.ForReasonCount, i.Reasons.Count(x => x.Side == Sides.For)),
        DigestReasonCount.Shown(i.AgainstReasonCount, i.Reasons.Count(x => x.Side == Sides.Against)),
        Map(i.Organisations))
    {
        Committee = i.Committee is { } c
            ? new(c.Committee, c.CommitteeName, c.Day, c.StartsAt)
            : null,
        ForConfirmed = i.ForConfirmed,
        AgainstConfirmed = i.AgainstConfirmed,
        Proposals = Map(i.Proposals),
    };

    /// <summary>The organisations' line (design 8.14.4); null stays null: a snapshot made before it was kept shows none.</summary>
    private static List<DigestOrganisationResponse>? Map(IReadOnlyList<DigestOrganisation>? organisations) =>
        organisations?.Select(o => new DigestOrganisationResponse(o.Stance, o.OrganisationId, o.Slug, o.Name, o.StatementId)).ToList();

    private static List<DigestReasonProposalResponse> Map(IReadOnlyList<DigestReasonProposal> named) => named.Select(p => new DigestReasonProposalResponse(p.Title, p.ByAi)).ToList();

    private static DigestProposalsResponse? Map(DigestProposals? proposals) =>
        proposals is null ? null : new(
            proposals.Named.Select(p => new DigestProposalResponse(p.Id, p.Title, p.TitleByAi, p.Names, p.Institution, p.Supporters, p.Against, p.Refused?.Select(r => new DigestRefusalResponse(r.On, r.Parts)).ToList()) { Confirmed = p.Confirmed }).ToList(),
            proposals.Open, proposals.For.ToResponse(), proposals.Against.ToResponse());
}

/// <summary>
/// The handler of the summaries' reads (design 8.7, 8.12.2, 8.19), the one place each is written: <c>Endpoints/Digests</c> and
/// <see cref="ServerDigestsApi"/> both call it. The moderators' screen applies the moderators' policy to the current request
/// itself (<c>forbidden</c>); over HTTP the endpoint's <c>RequireAuthorization</c> answers first.
/// </summary>
internal sealed class DigestReads(IDigests digests, IMpMailAdministration mpMail, RecordOfRequest records, ISettings settings, IHttpContextAccessor accessor)
{
    private static readonly Error DigestNotFound = Error.NotFound("digest.not-found");

    /// <summary>The current values of every rule that decides what MPs receive, and sending as it is now (design 8.19.1).</summary>
    public async Task<Result<DigestRulesResponse>> RulesAsync(CancellationToken ct)
    {
        var minimum = await settings.GetAsync(SettingKeys.DigestThresholdMinimum, ct);
        var sending = await digests.SendingAsync(ct);
        return new DigestRulesResponse(
            Math.Max(await settings.GetAsync(SettingKeys.DigestThresholdDefault, ct), minimum),
            minimum,
            await settings.GetAsync(SettingKeys.DigestWeekly, ct),
            await settings.GetAsync(SettingKeys.DigestBeforeVote, ct),
            await settings.GetAsync(SettingKeys.DigestMaxPerWeek, ct),
            await settings.GetAsync(SettingKeys.DigestNotableChange, ct),
            await settings.GetAsync(SettingKeys.SurgeMinimumShare, ct),
            await settings.GetAsync(SettingKeys.SurgeMinimumAccounts, ct),
            await settings.GetAsync(SettingKeys.SurgeWindowHours, ct),
            GroupMinimum: await settings.GetAsync(SettingKeys.DigestPartyGroupMinimum, ct),
            OlderThanDays: 30,
            ReasonsPerSide: 2,
            Sending: sending.Mode,
            SendingSetting: sending.Setting,
            ReviewHours: await settings.GetAsync(SettingKeys.DigestReviewHours, ct))
        {
            ProposalMinimum = await settings.GetAsync(SettingKeys.DigestProposalMinimum, ct),
            ProposalSideMinimum = await settings.GetAsync(SettingKeys.ProposalsSideMinimum, ct),
            ConfirmedMinimum = await settings.GetAsync(SettingKeys.IdentityEnabled, ct) ? await settings.GetAsync(SettingKeys.IdentityGroupMinimum, ct) : null,
            ProposalsPerBill = DigestProposalRules.Most,
            BeforeCommittee = await settings.GetAsync(SettingKeys.DigestBeforeCommittee, ct),
            ProposalBringsBill = Math.Max(
                await settings.GetAsync(SettingKeys.DigestProposalBringsBill, ct), await settings.GetAsync(SettingKeys.DigestProposalMinimum, ct)),
        };
    }

    /// <summary>Only sending as it is now (design 8.19.1), as <see cref="RulesAsync"/> answers it, without the other rules' settings.</summary>
    public async Task<Result<DigestSendingResponse>> SendingAsync(CancellationToken ct) =>
        new DigestSendingResponse((await digests.SendingAsync(ct)).Mode);

    /// <summary>The introduction letters sent to MPs (design 8.19.5), public.</summary>
    public async Task<Result<IReadOnlyList<IntroductionLetterResponse>>> IntroductionAsync(CancellationToken ct) =>
        Result<IReadOnlyList<IntroductionLetterResponse>>.Success((await mpMail.SentIntroductionsAsync(ct)).Select(DigestMapping.Public).ToList());

    /// <summary>The moderators' summaries screen (design 8.19.2): sending now, the prepared summaries first, then the latest gone.</summary>
    public async Task<Result<DigestModerationResponse>> ModerationAsync(CancellationToken ct)
    {
        if (!await ServerStaff.IsAllowedAsync(accessor, Policies.Moderator))
        {
            return Error.Forbidden("forbidden");
        }

        var sending = await digests.SendingAsync(ct);
        var runs = await digests.ReviewAsync(ct);
        return new DigestModerationResponse(sending.Mode, sending.Setting, sending.Lock, runs.Select(DigestMapping.Map).ToList());
    }

    public async Task<Result<IReadOnlyList<DigestRunResponse>>> DigestsAsync(CancellationToken ct) =>
        Result<IReadOnlyList<DigestRunResponse>>.Success((await digests.ListAsync(ct)).Select(DigestMapping.Map).ToList());

    /// <summary>The summaries of one day; <c>digest.not-found</c> for a day without one, or none (<see cref="Day"/>).</summary>
    public async Task<Result<IReadOnlyList<DigestRunResponse>>> OnDateAsync(DateOnly? date, CancellationToken ct)
    {
        var runs = date is { } day ? await digests.OnDateAsync(day, ct) : [];
        return runs.Count == 0 ? DigestNotFound : Result<IReadOnlyList<DigestRunResponse>>.Success(runs.Select(DigestMapping.Map).ToList());
    }

    /// <summary>The day in the address (<c>yyyy-MM-dd</c>), or none: a day that cannot be read has no summary.</summary>
    public static DateOnly? Day(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day) ? day : null;

    /// <summary>
    /// The summaries that held the bill on <paramref name="number"/> (design 8.7); none for an active bill without a record,
    /// not found like the bill itself, and not found for a hidden record.
    /// </summary>
    public async Task<Result<IReadOnlyList<RecordDigestResponse>>> ForRecordAsync(string number, CancellationToken ct)
    {
        var record = await records.GetAsync(number, ct);
        if (!record.IsSuccess)
        {
            return record.Error!;
        }

        if (record.Value.Status is not (BillRecordStatuses.Open or BillRecordStatuses.Closed))
        {
            return Error.NotFound("record.not-found");
        }

        if (record.Value.Id is not { } id)
        {
            return Result<IReadOnlyList<RecordDigestResponse>>.Success([]);
        }

        // Each run of ForRecordAsync carries exactly this record's item.
        return Result<IReadOnlyList<RecordDigestResponse>>.Success((await digests.ForRecordAsync(id, ct))
            .Select(r => new RecordDigestResponse(r.Id, r.Kind, r.RunDate, r.SittingDate, r.Status, r.MpCount, DigestMapping.Map(r.Items.Single())))
            .ToList());
    }

    /// <summary>
    /// The day the next summary holding the bill's record on <paramref name="number"/> goes (design 8.12.2, owner 2026-11-18);
    /// none for a bill without a record or a closed one; not found like the bill itself, and for a hidden record.
    /// </summary>
    public async Task<Result<RecordNextDigestResponse>> NextForRecordAsync(string number, CancellationToken ct)
    {
        var record = await records.GetAsync(number, ct);
        if (!record.IsSuccess)
        {
            return record.Error!;
        }

        if (record.Value.Status is not (BillRecordStatuses.Open or BillRecordStatuses.Closed))
        {
            return Error.NotFound("record.not-found");
        }

        return record.Value is { Status: BillRecordStatuses.Open, Id: { } id }
            ? new RecordNextDigestResponse(await digests.NextForRecordAsync(id, ct))
            : new RecordNextDigestResponse(null);
    }
}

/// <summary>Server-side <see cref="IDigestsApi"/> for the pages, through <see cref="DigestReads"/>; the moderators' writes are sent by the browser.</summary>
internal sealed class ServerDigestsApi(DigestReads reads, ErrorMapper errors) : IDigestsApi
{
    public async Task<ApiResult<DigestRulesResponse>> GetRulesAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.RulesAsync(cancellationToken));

    public async Task<ApiResult<DigestSendingResponse>> GetSendingAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.SendingAsync(cancellationToken));

    public async Task<ApiResult<IReadOnlyList<IntroductionLetterResponse>>> GetIntroductionAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.IntroductionAsync(cancellationToken));

    public async Task<ApiResult<DigestModerationResponse>> GetModerationAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ModerationAsync(cancellationToken));

    public Task<ApiResult<DigestRunResponse>> ApproveAsync(Guid runId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IDigestsApi>();

    public Task<ApiResult<DigestRunResponse>> CancelAsync(Guid runId, CancelDigestRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IDigestsApi>();

    public async Task<ApiResult<IReadOnlyList<DigestRunResponse>>> GetDigestsAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.DigestsAsync(cancellationToken));

    public async Task<ApiResult<IReadOnlyList<DigestRunResponse>>> GetDigestAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.OnDateAsync(date, cancellationToken));

    public async Task<ApiResult<IReadOnlyList<RecordDigestResponse>>> GetRecordDigestsAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ForRecordAsync(number, cancellationToken));

    public async Task<ApiResult<RecordNextDigestResponse>> GetRecordNextDigestAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.NextForRecordAsync(number, cancellationToken));
}
