using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Admin;
using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals;
using Lt2.Audit;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Endpoints.Admin;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>Hand-written mapping between the Appeals module and the API contracts.</summary>
internal static class AppealMapping
{
    public static SideCountsResponse Map(SideCounts c) =>
        new(c.For, c.ForOlderThan30Days, c.Against, c.AgainstOlderThan30Days) { ForConfirmed = c.ForConfirmed, AgainstConfirmed = c.AgainstConfirmed };

    public static ThresholdResponse Map(ThresholdInfo t) => new(t.Value, t.SetBy, t.Note, t.Participants, t.Reached, t.EnteredSummaries);

    public static BillRefResponse Map(BillFacts b) => new(b.Number, b.Title);

    public static ReasonResponse Map(ReasonInfo r) => new(r.Id, r.Side, r.Text, r.AuthorName, r.Endorsements, r.Status, r.CreatedAt, r.AuthorProfileId) { Comments = r.Comments, Proposals = Map(r.Proposals) };

    /// <summary>The proposals a text is about (design 8.33.7).</summary>
    public static IReadOnlyList<NamedProposalResponse> Map(IReadOnlyList<ProposalTitle> named) =>
        named.Select(p => new NamedProposalResponse(p.Id, p.Title, p.Makers.Names, p.Makers.Institution)).ToList();

    public static BillRecordResponse Map(BillRecordInfo a) => new(
        a.Id, Map(a.Bill), a.Status, a.Description, a.DescriptionSource, Map(a.Counts), Map(a.Threshold),
        a.Reasons.Select(Map).ToList(), Map(a.Surge), a.ClosingVoteId, a.ClosedAt, Map(a.Planned), a.HiddenStatement, a.DescriptionUrl, a.DescriptionAt,
        a.Cards?.Select(Map).ToList(), Map(a.ReasonTotals ?? ReasonTotals.None), a.ClosedReason, a.ClosedDecidedOn, a.ClosedSourceUrl, a.PlainTitle,
        a.DescriptionReported, a.DescriptionCheckedAt, Map(a.BroadInterest));

    public static BroadInterestResponse? Map(BroadInterestInfo? i) => i is null ? null : new(i.Reason, i.By);

    public static AuthorCardResponse Map(AuthorCard c) => new(c.ProfileId, c.Name, c.About);

    public static ReasonTotalsResponse Map(ReasonTotals t) => new(t.For, t.Against);

    public static ReasonPageResponse Map(ReasonPage p) => new(p.Side, p.Items.Select(Map).ToList(), p.Total, p.NextCursor, p.Cards.Select(Map).ToList());

    public static ReasonOnBillResponse Map(ReasonOnBill r) => new(r.BillNumber, Map(r.Reason), r.Cards.Select(Map).ToList());

    public static PlannedDateResponse? Map(PlannedDate? p) => p is null ? null : new(p.Date, p.Stage, p.SourceUrl, p.SetByModerator, p.Approved);

    public static SurgeResponse? Map(SurgeInfo? s) => s is null ? null : new(s.SharePercent, s.WindowHours);

    public static BillListResponse Map(BillListPage p) => new(
        p.Items.Select(i => new BillListItemResponse(i.Id, new BillRefResponse(i.Bill.Number, i.Bill.Title, i.PlainTitle), i.Status, Map(i.Counts), Map(i.Threshold), Map(i.Planned), i.Arguments, i.LastActivityAt)
        {
            BroadInterest = i.BroadInterest,
        }).ToList(),
        p.Total,
        p.NextCursor)
    {
        OtherTotal = p.OtherTotal,
        AllTotal = p.AllTotal,
        BroadInterestTotal = p.MarkedTotal,
    };

    public static MyBillRecordResponse Map(MyBillRecord m) =>
        new(m.Side, m.Endorsed, m.EndorsementsLeft, m.MyReasons.Select(Map).ToList(), m.ReasonsLeft, m.HasPositionConsent) { Editable = m.Editable, HiddenStatements = m.HiddenStatements, Uncounted = m.Uncounted, SupportedProposals = m.SupportedProposals, HasPublishedReason = m.HasPublishedReason };

    public static AppealRulesResponse Map(AppealRulesInfo r) =>
        new(r.ThresholdDefault, r.ThresholdMinimum, r.TextMaxLength, r.ReasonsPerPerson, r.EndorsementsPerPerson, r.DescriptionMaxLength, r.AiSummaries) { MinReasonWords = r.MinReasonWords };

    public static QueueReportResponse Map(QueueReport r) => new(r.Id, r.Ground, r.Text, r.CreatedAt);

    public static ModerationBillResponse Map(ModerationBillState s) =>
        new(s.Id, s.BillNumber, s.Status, s.Description, s.DescriptionSource, s.Threshold, s.ThresholdSetBy, s.Held, Map(s.Planned), s.HasOpenItems,
            s.Reasons.Select(Map).ToList(), s.DescriptionUrl, s.DescriptionReports.Select(Map).ToList(), s.ClosedReason, s.PlainTitle,
            s.CheckNote, s.CheckFindings, Map(s.BroadInterest));

    public static QueueReasonResponse Map(QueueReason r) => new(
        r.Id, r.RecordId, Map(r.Bill), r.Side, r.Text, r.AuthorName, r.Status, r.Seen, r.Flags, r.Reports.Select(Map).ToList(),
        r.MergeCandidates.Select(Map).ToList(), r.CreatedAt, r.RecordStatus) { Comments = r.Comments, Proposals = Map(r.Proposals) };

    public static ModerationQueueResponse Map(ModerationItems q) => new(
        q.Records.Select(a => new QueueRecordResponse(
            a.Id, Map(a.Bill), a.Description, a.DescriptionSource, a.Threshold, a.Reports.Select(Map).ToList(), Map(a.Surge), Map(a.Planned),
            a.DateFlags.Select(f => new QueueFlagResponse(f.Id, f.Kind, f.Link, f.Note, f.CreatedAt, f.Date)).ToList(),
            a.UnderThresholdOnAgenda, a.Held, a.Participants, a.DescriptionUrl, a.Status, a.PlainTitle)).ToList(),
        q.Reasons.Select(Map).ToList(),
        q.RecordsTotal,
        q.ReasonsTotal);

    public static DescriptionAskResponse Map(DescriptionAskState s) => new(s.Asks, s.Asked, s.Open);

    public static UndescribedBillsResponse Map(UndescribedBills u) => new(
        u.Bills.Select(b => new UndescribedBillResponse(
            new BillRefResponse(b.Bill.Number, b.Bill.Title), b.Participants, b.Arguments, b.Followers, Map(b.Planned), b.Asks, b.Finished)).ToList(),
        u.Total);

    public static DescriptionChecksResponse Map(DescriptionChecks c) => new(
        c.Bills.Select(b => new DescriptionCheckResponse(
            new BillRefResponse(b.Bill.Number, b.Bill.Title, b.PlainTitle), b.DescriptionSource, b.DescribedAt, b.CheckedAt, b.Checkpoint, b.Since,
            b.ActKind, b.ActNumber, b.ActUrl, b.Finished,
            b.Unread is { } u ? new UnreadDescriptionResponse(u.Asks, u.Participants, u.Arguments, u.Followers, Map(u.Planned)) : null,
            b.Note, b.Findings)).ToList(),
        c.Total);

    public static HiddenItemsResponse Map(HiddenItems h) => new(
        h.Records.Select(a => new HiddenRecordResponse(a.Id, Map(a.Bill), a.Description, a.HiddenAt, a.HiddenBy, a.Statement, a.RestoresAs)).ToList(),
        h.Reasons.Select(r => new HiddenReasonResponse(
            r.Id, Map(r.Bill), r.Side, r.Text, r.AuthorName, r.HiddenAt, r.HiddenBy, r.Statement, r.Restorable)).ToList());

    public static NewReason ToModule(ReasonRequest r) => new(r.Side, r.Text, r.ProposalIds);

    public static NewReport ToModule(ReportRequest r) => new(r.TargetKind, r.TargetId, r.Ground, r.Text);

    public static ModeratorDescription ToModule(ModeratorDescriptionRequest r) => new(r.Description, r.Statement, r.FromDraft, r.DescriptionUrl, r.PlainTitle, r.WrittenByAi);

    public static DescriptionRevisionResponse Map(DescriptionRevision r) =>
        new(r.ChangedAt, r.OldText, r.NewText, r.TextChanged, r.OldTitle, r.NewTitle, r.TitleChanged, r.OldUrl, r.NewUrl, r.UrlChanged, r.Confirmed, r.Statement, r.Checked);

    public static RecordClosure ToModule(CloseRecordRequest r) => new(r.Reason, r.DecidedOn, r.SourceUrl, r.Statement);

    public static MyRestrictionResponse Map(MyRestriction? r) => r is null ? new(false, null, null) : new(true, r.Until, r.Statement);

    public static RestrictionResponse Map(RestrictionInfo r) => new(r.Id, r.DisplayName, r.Until, r.Statement, r.SetAt, r.Holds, r.LiftedAt, r.LiftStatement);

    public static AuthorViewResponse Map(AuthorView v) => new(
        v.DisplayName,
        v.Reasons.Select(r => new AuthorReasonResponse(r.Id, r.BillNumber, r.Side, r.Text, r.Status, r.CreatedAt)).ToList(),
        v.Actions.Select(m => new ModerationEntryResponse(m.TargetKind, m.Action, m.Statement, m.At)).ToList(),
        v.Restrictions.Select(Map).ToList());

    /// <summary>The moderators' contact address for objecting (configuration <c>Moderation:ContactAddress</c>), if set.</summary>
    public static string? Contact(IConfiguration configuration) =>
        configuration["Moderation:ContactAddress"] is { Length: > 0 } address ? address : null;

    /// <summary>The moderator for the audit log: the role that works in this session (moderator first).</summary>
    public static async Task<StaffActor> ModeratorAsync(IIdentityModule identity, ClaimsPrincipal user, string? ipHash, CancellationToken cancellationToken)
    {
        var session = await identity.GetStaffSessionAsync(user, cancellationToken);
        var role = session.Has(Roles.Moderator) ? Roles.Moderator : Roles.Administrator;
        return new StaffActor(user.UserId() ?? throw new InvalidOperationException("A moderator is signed in."), role, ipHash);
    }
}

/// <summary>
/// The handler of the Appeals reads (design 8.8, 8.12, 8.13), the one place each is written: the HTTP endpoints
/// (<c>Endpoints/Appeals</c>) and the server-rendered pages (<see cref="ServerAppealsApi"/>) both call it. It maps the module's
/// answers to the contracts (<see cref="AppealMapping"/>); a bill's record is read once per request (<see cref="RecordOfRequest"/>).
/// The caller's own reads (<see cref="MineAsync"/>, <see cref="MyRestrictionAsync"/>) apply the members' policy to the current
/// request themselves: <c>auth.required</c> without a session, <c>forbidden</c> without the policy (over HTTP the endpoint's
/// <c>RequireAuthorization</c> answers first).
/// </summary>
internal sealed class AppealsReads(
    IAppealsModule appeals, Lt2.Notifications.IFollows follows, RecordOfRequest record, IDescriptionAsks asks, BillListReads list, FollowsOfRequest followsOfRequest, IHttpContextAccessor accessor)
{
    private static readonly Error SignInRequired = Error.Unauthorized("auth.required");

    public async Task<Result<AppealRulesResponse>> RulesAsync(CancellationToken ct) =>
        AppealMapping.Map(await appeals.RulesAsync(ct));

    /// <summary>Design 8.12.5: <paramref name="limit"/> is already read by <see cref="BillListLimits"/>.</summary>
    /// <summary>
    /// The bills list (design 8.12.5). With <paramref name="mine"/> ("Mano"), only the bills the signed-in member follows,
    /// read from the Notifications module and handed to the list as one more set of bills to keep; anyone else is refused.
    /// </summary>
    public async Task<Result<BillListResponse>> AppealsAsync(
        string? search, bool planned, bool closed, string? cursor, string? sort, int limit, string? committee, bool inCommittee, bool mine, bool broadInterest, CancellationToken ct)
    {
        IReadOnlySet<string>? followed = null;
        if (mine)
        {
            var read = await followsOfRequest.BillsAsync(ct);
            if (!read.IsSuccess)
            {
                return read.Error!;
            }

            followed = read.Value;
        }

        return await list.ListAsync(new BillListQuery(search, planned, closed, cursor, sort, limit) { BroadInterestOnly = broadInterest }, committee, inCommittee, followed, ct);
    }

    public async Task<Result<BillRecordResponse>> RecordAsync(string number, CancellationToken ct) =>
        Mapped(await record.GetAsync(number, ct), AppealMapping.Map);

    /// <summary>The record's description only (the link previews, design 8.13.1): neither its sides counted nor its arguments read.</summary>
    public async Task<Result<RecordDescriptionResponse>> RecordDescriptionAsync(string number, CancellationToken ct) =>
        Mapped(await appeals.RecordDescriptionAsync(number, ct), d => new RecordDescriptionResponse(d.Status, d.Description, d.DescriptionSource, d.PlainTitle, d.DescriptionReported));

    public async Task<Result<IReadOnlyList<DescriptionRevisionResponse>>> HistoryAsync(string number, CancellationToken ct) =>
        Mapped(await appeals.HistoryAsync(number, ct), rows => (IReadOnlyList<DescriptionRevisionResponse>)rows.Select(AppealMapping.Map).ToList());

    /// <summary>A side's page of arguments; a missing side is <c>side.invalid</c>, a limit out of range the nearest one allowed (<see cref="ReasonLimits"/>).</summary>
    public async Task<Result<ReasonPageResponse>> ReasonsAsync(string number, string? side, string? cursor, int? limit, CancellationToken ct) =>
        Mapped(await appeals.ReasonsAsync(number, side ?? "", cursor, limit, ct), AppealMapping.Map);

    public async Task<Result<ReasonOnBillResponse>> ReasonAsync(Guid reasonId, CancellationToken ct) =>
        Mapped(await appeals.ReasonAsync(reasonId, ct), AppealMapping.Map);

    /// <summary>
    /// The caller's own part on the bill (<c>GET /record/mine</c>), with whether they follow it, composed here from the
    /// Notifications module as <c>/me/bills</c> is.
    /// </summary>
    public async Task<Result<MyBillRecordResponse>> MineAsync(string number, CancellationToken ct)
    {
        if (await MemberAsync() is not { } userId)
        {
            return Refused();
        }

        var mine = await appeals.MineAsync(number, userId, ct);
        if (!mine.IsSuccess)
        {
            return mine.Error!;
        }

        var following = await follows.IsFollowingAsync(userId, FollowKinds.Bill, number, ct);
        return AppealMapping.Map(mine.Value) with { Following = following.IsSuccess && following.Value };
    }

    public async Task<Result<MyRestrictionResponse>> MyRestrictionAsync(CancellationToken ct) =>
        await MemberAsync() is { } userId ? AppealMapping.Map(await appeals.MyRestrictionAsync(userId, ct)) : Refused();

    /// <summary>Public; whether the caller asked is null for a visitor.</summary>
    public async Task<Result<DescriptionAskResponse>> DescriptionAskAsync(string number, CancellationToken ct) =>
        Mapped(await asks.StateAsync(number, UserId, ct), AppealMapping.Map);

    private Guid? UserId => accessor.HttpContext?.User.UserId();

    private async Task<Guid?> MemberAsync() =>
        UserId is { } id && await ServerStaff.IsAllowedAsync(accessor, Policies.Member) ? id : null;

    private Error Refused() => UserId is null ? SignInRequired : Error.Forbidden("forbidden");

    private static Result<TOut> Mapped<TIn, TOut>(Result<TIn> result, Func<TIn, TOut> map) =>
        result.IsSuccess ? map(result.Value) : result.Error!;
}

/// <summary>
/// Server-side <see cref="IAppealsApi"/> (design 3.1): the server-rendered pages and the prerendered interactive components
/// read through <see cref="AppealsReads"/> in-process, as the signed-in person of the current request; every write is sent by
/// the browser over HTTP (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerAppealsApi(AppealsReads reads, ErrorMapper errors) : IAppealsApi
{
    public async Task<ApiResult<AppealRulesResponse>> GetRulesAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.RulesAsync(cancellationToken));

    public async Task<ApiResult<BillListResponse>> GetAppealsAsync(
        string? search = null, bool planned = false, bool closed = false, string? cursor = null, string? sort = null, int? limit = null, string? committee = null,
        bool inCommittee = false, bool mine = false, bool broadInterest = false, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.AppealsAsync(search, planned, closed, cursor, sort, BillListLimits.Of(limit), committee, inCommittee, mine, broadInterest, cancellationToken));

    public async Task<ApiResult<BillRecordResponse>> GetRecordAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.RecordAsync(number, cancellationToken));

    public async Task<ApiResult<RecordDescriptionResponse>> GetRecordDescriptionAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.RecordDescriptionAsync(number, cancellationToken));

    public async Task<ApiResult<IReadOnlyList<DescriptionRevisionResponse>>> GetHistoryAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.HistoryAsync(number, cancellationToken));

    public async Task<ApiResult<ReasonPageResponse>> GetReasonsAsync(string number, string side, string? cursor = null, int? limit = null, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ReasonsAsync(number, side, cursor, limit, cancellationToken));

    public async Task<ApiResult<ReasonOnBillResponse>> GetReasonAsync(Guid reasonId, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ReasonAsync(reasonId, cancellationToken));

    public async Task<ApiResult<MyBillRecordResponse>> GetMineAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MineAsync(number, cancellationToken));

    public Task<ApiResult> TakePositionAsync(string number, PositionRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public Task<ApiResult> ClearPositionAsync(string number, PositionRequest? request = null, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public Task<ApiResult<IReadOnlyList<ReasonResponse>>> FindSimilarAsync(string number, ReasonRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public Task<ApiResult<ReasonCreatedResponse>> WriteReasonAsync(string number, ReasonRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public Task<ApiResult<ReasonCreatedResponse>> EditReasonAsync(Guid reasonId, ReasonRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public Task<ApiResult> EndorseAsync(Guid reasonId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public async Task<ApiResult<DescriptionAskResponse>> GetDescriptionAskAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.DescriptionAskAsync(number, cancellationToken));

    public Task<ApiResult> AskDescriptionAsync(string number, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public Task<ApiResult> WithdrawDescriptionAskAsync(string number, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public Task<ApiResult> RemoveEndorsementAsync(Guid reasonId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public Task<ApiResult> WithdrawReasonAsync(Guid reasonId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public async Task<ApiResult<MyRestrictionResponse>> GetMyRestrictionAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MyRestrictionAsync(cancellationToken));

    public Task<ApiResult> ReportAsync(ReportRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();

    public Task<ApiResult> FlagDateAsync(string number, FlagRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAppealsApi>();
}

/// <summary>
/// The handler of the moderators' Appeals reads (design 8.3, 8.12.3), called by the endpoints (<c>Endpoints/Moderation</c>)
/// and the prerendered moderation pages (<see cref="ServerModerationApi"/>). Each applies the moderators' policy to the current
/// request itself (<c>forbidden</c>), so no caller reads it without; over HTTP the endpoint's <c>RequireAuthorization</c>
/// answers first.
/// </summary>
internal sealed class ModerationReads(IAppealsModeration moderation, ModerationCountReads counts, IHttpContextAccessor accessor)
{
    private static readonly Error Forbidden = Error.Forbidden("forbidden");

    public async Task<Result<AuthorViewResponse>> AuthorOfReasonAsync(Guid reasonId, CancellationToken ct)
    {
        if (!await IsModeratorAsync())
        {
            return Forbidden;
        }

        var result = await moderation.AuthorOfReasonAsync(reasonId, ct);
        return result.IsSuccess ? AppealMapping.Map(result.Value) : result.Error!;
    }

    public async Task<Result<IReadOnlyList<RestrictionResponse>>> RestrictionsAsync(CancellationToken ct) =>
        await IsModeratorAsync()
            ? (await moderation.RestrictionsAsync(ct)).Select(AppealMapping.Map).ToList()
            : Forbidden;

    /// <summary>Both lists, or only <see cref="QueueLists.Records"/> or <see cref="QueueLists.Reasons"/>; another is <c>queue.list-invalid</c>.</summary>
    public async Task<Result<ModerationQueueResponse>> QueueAsync(string? list, CancellationToken ct)
    {
        if (!await IsModeratorAsync())
        {
            return Forbidden;
        }

        return list is null or QueueLists.Records or QueueLists.Reasons
            ? AppealMapping.Map(await moderation.QueueAsync(list is null or QueueLists.Records, list is null or QueueLists.Reasons, ct))
            : Error.Validation("queue.list-invalid", "list");
    }

    public async Task<Result<ModerationCountsResponse>> CountsAsync(CancellationToken ct) =>
        await IsModeratorAsync() ? await counts.CountsAsync(ct) : Forbidden;

    public async Task<Result<UndescribedBillsResponse>> UndescribedAsync(CancellationToken ct) =>
        await IsModeratorAsync() ? AppealMapping.Map(await moderation.UndescribedAsync(ct)) : Forbidden;

    public async Task<Result<DescriptionChecksResponse>> DescriptionChecksAsync(CancellationToken ct) =>
        await IsModeratorAsync() ? AppealMapping.Map(await moderation.DescriptionChecksAsync(ct)) : Forbidden;

    public async Task<Result<HiddenItemsResponse>> HiddenAsync(CancellationToken ct) =>
        await IsModeratorAsync() ? AppealMapping.Map(await moderation.HiddenAsync(ct)) : Forbidden;

    public async Task<Result<ModerationBillResponse>> BillAsync(string number, CancellationToken ct)
    {
        if (!await IsModeratorAsync())
        {
            return Forbidden;
        }

        var result = await moderation.BillStateAsync(number, ct);
        return result.IsSuccess ? AppealMapping.Map(result.Value) : result.Error!;
    }

    public async Task<Result<AiStatusResponse>> AiAsync() =>
        await IsModeratorAsync() ? new AiStatusResponse(moderation.DraftAvailable, moderation.ReadsOfficialTexts) : Forbidden;

    private Task<bool> IsModeratorAsync() => ServerStaff.IsAllowedAsync(accessor, Policies.Moderator);
}

/// <summary>
/// Server-side <see cref="IModerationApi"/>, for the prerendered moderation page: <see cref="ModerationReads"/>, which applies
/// the policy. Every action is sent by the browser over HTTP (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerModerationApi(ModerationReads reads, ErrorMapper errors) : IModerationApi
{
    public async Task<ApiResult<AuthorViewResponse>> GetAuthorOfReasonAsync(Guid reasonId, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.AuthorOfReasonAsync(reasonId, cancellationToken));

    public Task<ApiResult<RestrictionCreatedResponse>> RestrictAuthorOfReasonAsync(Guid reasonId, RestrictionRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public async Task<ApiResult<IReadOnlyList<RestrictionResponse>>> GetRestrictionsAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.RestrictionsAsync(cancellationToken));

    public Task<ApiResult> LiftRestrictionAsync(Guid restrictionId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public async Task<ApiResult<ModerationQueueResponse>> GetQueueAsync(string? list = null, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.QueueAsync(list, cancellationToken));

    public async Task<ApiResult<ModerationCountsResponse>> GetCountsAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.CountsAsync(cancellationToken));

    public async Task<ApiResult<UndescribedBillsResponse>> GetUndescribedAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.UndescribedAsync(cancellationToken));

    public async Task<ApiResult<DescriptionChecksResponse>> GetDescriptionChecksAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.DescriptionChecksAsync(cancellationToken));

    public Task<ApiResult> KeepRecordAsync(Guid recordId, ModerationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public async Task<ApiResult<HiddenItemsResponse>> GetHiddenAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.HiddenAsync(cancellationToken));

    public Task<ApiResult> RestoreRecordAsync(Guid recordId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> RestoreReasonAsync(Guid reasonId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> HideRecordAsync(Guid recordId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> CloseRecordAsync(Guid recordId, CloseRecordRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> ReopenRecordAsync(Guid recordId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public async Task<ApiResult<ModerationBillResponse>> GetBillAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.BillAsync(number, cancellationToken));

    public Task<ApiResult<BillRecordIdResponse>> EnsureRecordAsync(string number, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> WriteDescriptionAsync(string number, ModeratorDescriptionRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> ConfirmDescriptionAsync(string number, ModerationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> RemoveDescriptionAsync(string number, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> SetBroadInterestAsync(string number, BroadInterestRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> CheckDescriptionAsync(string number, DescriptionCheckRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> SetThresholdAsync(Guid recordId, ModeratorThresholdRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> PublishReasonAsync(Guid reasonId, ModerationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> HideReasonAsync(Guid reasonId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> MergeReasonAsync(Guid reasonId, MergeReasonRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> SetPlannedAsync(Guid recordId, ModeratorPlannedRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> HoldAsync(Guid recordId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> ReleaseAsync(Guid recordId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public Task<ApiResult> UrgentAsync(Guid recordId, Lt2.Api.Contracts.Digests.UrgentDigestRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();

    public async Task<ApiResult<AiStatusResponse>> GetAiAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.AiAsync());

    public Task<ApiResult<DescriptionDraftResponse>> DraftDescriptionAsync(string number, DescriptionDraftRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IModerationApi>();
}

/// <summary>
/// The policy checks of the handlers (<c>*Reads</c>): the same policies the endpoints require, applied to the current
/// request, so a server-side client never reads past them.
/// </summary>
internal static class ServerStaff
{
    public static async Task<bool> IsAllowedAsync(IHttpContextAccessor accessor, string policy)
    {
        var http = accessor.HttpContext;
        if (http is null)
        {
            return false;
        }

        // The staff rules are read once per request and shared by every check in it (Identity's SessionFactsReader), each
        // read on a context of its own, so the components prerendered side by side on one page may ask at the same time.
        var authorization = http.RequestServices.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
        return (await authorization.AuthorizeAsync(http.User, http, policy)).Succeeded;
    }
}

/// <summary>
/// The handler of the administrators' reads (design 5.6, 6.2, 8.5.2), called by the endpoints (<c>Endpoints/Admin</c>) and the
/// prerendered settings page (<see cref="ServerAdminApi"/>). Each applies the administrators' policy to the current request
/// itself (<c>forbidden</c>); over HTTP the endpoint's <c>RequireAuthorization</c> answers first.
/// </summary>
internal sealed class AdminReads(
    ISettingsAdministration settings, IInvitations invitations, IOrganisations organisations, IIdentityAdministration administration,
    IPoliticians politicians, IMpDirectory mps, IHttpContextAccessor accessor)
{
    /// <summary>The days the invitation numbers cover when the request names none.</summary>
    public const int InvitationDays = 60;

    private static readonly Error Forbidden = Error.Forbidden("forbidden");

    public async Task<Result<IReadOnlyList<SettingResponse>>> SettingsAsync(CancellationToken ct) =>
        await IsAdministratorAsync() ? (await settings.ListAsync(ct)).Select(SettingMapping.ToResponse).ToList() : Forbidden;

    public async Task<Result<Lt2.Api.Contracts.Me.InvitationStatsResponse>> InvitationStatsAsync(int? days, string? code, CancellationToken ct) =>
        await IsAdministratorAsync()
            ? await InvitationMapping.MapAsync(await invitations.StatsAsync(days ?? InvitationDays, code, ct), organisations, ct)
            : Forbidden;

    public async Task<Result<IReadOnlyList<Lt2.Api.Contracts.Mps.AdminMpLinkResponse>>> MpLinksAsync(CancellationToken ct) =>
        await IsAdministratorAsync() ? Result<IReadOnlyList<Lt2.Api.Contracts.Mps.AdminMpLinkResponse>>.Success(await MpLinkList.ReadAsync(politicians, mps, ct)) : Forbidden;

    public async Task<Result<IReadOnlyList<Lt2.Api.Contracts.Admin.LockedAccountResponse>>> LockedAccountsAsync(CancellationToken ct) =>
        await IsAdministratorAsync() ? Result<IReadOnlyList<Lt2.Api.Contracts.Admin.LockedAccountResponse>>.Success(await AuthorLock.ListAsync(administration, ct)) : Forbidden;

    private Task<bool> IsAdministratorAsync() => ServerStaff.IsAllowedAsync(accessor, Policies.Administrator);
}

/// <summary>
/// Server-side <see cref="IAdminApi"/>, for the prerendered settings page: <see cref="AdminReads"/>, which applies the policy.
/// Every change is sent by the browser over HTTP (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerAdminApi(AdminReads reads, ErrorMapper errors) : IAdminApi
{
    public async Task<ApiResult<IReadOnlyList<SettingResponse>>> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.SettingsAsync(cancellationToken));

    public Task<ApiResult<SettingResponse>> UpdateSettingAsync(string key, UpdateSettingRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public async Task<ApiResult<Lt2.Api.Contracts.Me.InvitationStatsResponse>> GetInvitationStatsAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.InvitationStatsAsync(null, null, cancellationToken));

    /// <summary>Sent only by the browser, after the page's look-up form: a <c>POST</c>, so it runs over HTTP like a write.</summary>
    public Task<ApiResult<Lt2.Api.Contracts.Me.InvitationStatsResponse>> FindInvitationAsync(Lt2.Api.Contracts.Me.InvitationFindRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public Task<ApiResult> SwitchInvitationAsync(Guid invitationId, bool on, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public async Task<ApiResult<IReadOnlyList<Lt2.Api.Contracts.Mps.AdminMpLinkResponse>>> GetMpLinksAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MpLinksAsync(cancellationToken));

    public Task<ApiResult> EndMpLinkAsync(string slug, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public Task<ApiResult> LockAccountAsync(Lt2.Api.Contracts.Admin.AccountLockRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public Task<ApiResult> UnlockAccountAsync(Lt2.Api.Contracts.Admin.AccountLockRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public Task<ApiResult> ConfirmIdentityAsync(Lt2.Api.Contracts.Admin.ConfirmIdentityRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public Task<ApiResult> RemoveIdentityAsync(Lt2.Api.Contracts.Admin.RemoveIdentityRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public Task<ApiResult<Lt2.Api.Contracts.Admin.PasskeyCodeResponse>> CreatePasskeyCodeAsync(Lt2.Api.Contracts.Admin.PasskeyCodeRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public Task<ApiResult> LockAuthorAsync(Lt2.Api.Contracts.Admin.AuthorLockRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();

    public async Task<ApiResult<IReadOnlyList<Lt2.Api.Contracts.Admin.LockedAccountResponse>>> GetLockedAccountsAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.LockedAccountsAsync(cancellationToken));

    public Task<ApiResult> UnlockAccountByIdAsync(Guid id, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IAdminApi>();
}
