using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Organisations;
using Lt2.Appeals;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>Hand-written mapping between the organisations of the Appeals module and the API contracts (design 8.14.14).</summary>
internal static class OrganisationMapping
{
    public static OrganisationLabelResponse Map(OrganisationLabel l) => new(l.ConfirmedBy, l.Domain);

    public static StatementResponse Map(StatementInfo s) => new(s.Id, s.Stance, s.Text, s.Link, s.LinkHost, s.Goal, s.Progress, s.PublishedAt, s.EditedAt, s.Status) { Comments = s.Comments };

    public static OrganisationListResponse Map(OrganisationListPage p) =>
        new(p.Items.Select(i => new OrganisationSummaryResponse(i.Slug, i.Name, Map(i.Label), i.Status)).ToList(), p.Total);

    public static OrganisationProfileResponse Map(OrganisationProfile p) => new(
        p.Id, p.Slug, p.Name, p.Description, p.Website, p.Website is { } website ? UserLink.Host(website) : null, p.LegalCode, p.DeclaredLobbyist, Map(p.Label),
        p.Status, p.BlockStatement, p.RegisteredAt, p.ClosedAt,
        p.History.Select(h => new ProfileChangeResponse(h.At, h.Field, h.OldValue, h.NewValue)).ToList(),
        p.Statements.Select(s => new ProfileStatementResponse(
            AppealMapping.Map(s.Bill), Map(s.Statement), s.BillOpen,
            s.Earlier.Select(v => new StatementVersionResponse(v.ReplacedAt, v.Stance, v.Text, v.Link, v.Goal)).ToList())).ToList());

    public static BillStatementsResponse Map(BillStatements b) =>
        new(b.BillNumber, b.Open, b.Items.Select(i => new BillStatementResponse(i.OrganisationId, i.Slug, i.Name, Map(i.Label), Map(i.Statement))).ToList());

    public static MyOrganisationResponse Map(MyOrganisation m) => new(m.Slug, m.Name, m.Status, Map(m.Label));

    public static OrganisationManagementResponse Map(OrganisationManagement m) => new(
        m.IsRepresentative,
        m.Representatives.Select(r => new RepresentativeResponse(r.Id, r.DisplayName, r.IsMe, r.Since)).ToList(),
        m.DomainConfirmation,
        m.WebsiteHost,
        m.Statements.Select(s => new RepresentedStatementResponse(AppealMapping.Map(s.Bill), Map(s.Statement))).ToList(),
        m.Refusal)
    {
        KeptOutOfSummariesAt = m.KeptOutOfSummariesAt,
        KeptOutStatement = m.KeptOutStatement,
    };

    public static MyBillOrganisationResponse Map(MyBillOrganisation m) =>
        new(m.OrganisationId, m.Slug, m.Name, m.Status, Map(m.Label), m.Statement is { } s ? Map(s) : null, m.Refusal) { HiddenStatement = m.HiddenStatement };

    public static NewOrganisation ToModule(OrganisationRequest r) => new(r.Name, r.Description, r.Website, r.LegalCode, r.DeclaredLobbyist);

    public static NewStatement ToModule(OrganisationStatementRequest r) => new(r.Stance, r.Text, r.Link, r.Goal);

    public static InviteCreatedResponse Map(InviteCreated i) => new(i.Token, OrganisationLimits.InvitePath(i.Token), i.ExpiresAt);

    public static QueueStatementResponse Map(QueueStatement s) => new(
        s.Id, AppealMapping.Map(s.Bill), s.OrganisationId, s.Slug, s.OrganisationName, Map(s.Label), s.Stance, s.Text, s.Link, s.Goal, s.Status, s.Seen, s.Flags,
        s.Reports.Select(AppealMapping.Map).ToList(), s.PublishedAt, s.BillFinished);

    public static OrganisationModerationResponse Map(OrganisationModerationItems q) => new(
        q.Organisations.Select(o => new QueueOrganisationResponse(
            o.Id, o.Slug, o.Name, o.Description, o.Website, o.LegalCode, o.DeclaredLobbyist, Map(o.Label), o.Status, o.Seen, o.Changed, o.Flags,
            o.Reports.Select(AppealMapping.Map).ToList(), o.History.Select(h => new ProfileChangeResponse(h.At, h.Field, h.OldValue, h.NewValue)).ToList(),
            o.ConfirmationNote, o.DomainBarred, o.RegisteredAt, o.KeptOutOfSummaries)).ToList(),
        q.Statements.Select(Map).ToList(),
        q.OrganisationsTotal,
        q.StatementsTotal);

    public static HiddenOrganisationsResponse Map(HiddenOrganisationItems h) => new(
        h.Organisations.Select(o => new HiddenOrganisationResponse(o.Id, o.Slug, o.Name, o.BlockedAt, o.BlockedBy, o.Statement)).ToList(),
        h.Statements.Select(s => new HiddenStatementResponse(s.Id, AppealMapping.Map(s.Bill), s.OrganisationName, s.Stance, s.Text, s.HiddenAt, s.HiddenBy, s.Statement, s.Restorable)).ToList(),
        h.KeptOut.Select(o => new KeptOutOrganisationResponse(o.Id, o.Slug, o.Name, o.Status, o.KeptOutAt, o.KeptOutBy, o.Statement)).ToList());
}

/// <summary>
/// The handler of the organisations' reads (design 8.14.14), the one place each is written: the endpoints
/// (<c>Endpoints/Organisations</c>) and the server clients (<see cref="ServerOrganisationsApi"/>,
/// <see cref="ServerOrganisationModerationApi"/>) both call it. The caller's own answers apply the members' policy to the
/// current request (<c>auth.required</c> without a session, <c>forbidden</c> without the policy); the moderators' reads apply the moderators' policy to the current request themselves
/// (<c>forbidden</c>), and over HTTP the endpoint's <c>RequireAuthorization</c> answers first.
/// </summary>
internal sealed class OrganisationReads(
    IOrganisations organisations, IOrganisationModeration moderation, IOrganisationInvitations codes, IRepresentatives representatives, IFollowerCounts followers, IConfiguration configuration,
    FollowsOfRequest followsOfRequest, Lt2.Appeals.IAppealsModule appeals, IHttpContextAccessor accessor)
{
    private static readonly Error SignInRequired = Error.Unauthorized("auth.required");
    private static readonly Error Forbidden = Error.Forbidden("forbidden");

    /// <summary>The organisations (design 8.14.14); with <paramref name="mine"/> ("Tik mano"), only those the caller follows.</summary>
    public async Task<Result<OrganisationListResponse>> ListAsync(string? search, bool mine, CancellationToken ct)
    {
        var list = OrganisationMapping.Map(await organisations.ListAsync(search, ct));
        if (!mine)
        {
            return list;
        }

        var followed = await followsOfRequest.OrganisationsAsync(ct);
        if (!followed.IsSuccess)
        {
            return followed.Error!;
        }

        var kept = list.Items.Where(o => followed.Value.Contains(o.Slug)).ToList();
        return new OrganisationListResponse(kept, kept.Count);
    }

    /// <summary>The public profile with its bills' readable titles (design 8.13.1) and how many follow the organisation (design 8.11.2): a number only.</summary>
    public async Task<Result<OrganisationProfileResponse>> ProfileAsync(string slug, CancellationToken ct)
    {
        var found = await organisations.ProfileAsync(slug, ct);
        if (!found.IsSuccess)
        {
            return found.Error!;
        }

        var profile = OrganisationMapping.Map(found.Value!);
        var titles = await appeals.PlainTitlesAsync(profile.Statements.Select(s => s.Bill.Number).Distinct().ToList(), ct);
        return profile with
        {
            Followers = await followers.OrganisationAsync(profile.Id, ct),
            Statements = profile.Statements
                .Select(s => titles.TryGetValue(s.Bill.Number, out var title) ? s with { Bill = s.Bill with { PlainTitle = title.Title } } : s).ToList(),
        };
    }

    public async Task<Result<BillStatementsResponse>> OnBillAsync(string number, CancellationToken ct) =>
        Map(await organisations.OnBillAsync(number, ct), OrganisationMapping.Map);

    public async Task<Result<IReadOnlyList<MyOrganisationResponse>>> MineAsync(CancellationToken ct) =>
        await MemberAsync() is { } id
            ? Result<IReadOnlyList<MyOrganisationResponse>>.Success((await organisations.MineAsync(id, ct)).Select(OrganisationMapping.Map).ToList())
            : Refused();

    public async Task<Result<OrganisationManagementResponse>> ManagementAsync(string slug, CancellationToken ct) =>
        await MemberAsync() is { } id ? await ManagementAsync(slug, id, ct) : Refused();

    private async Task<Result<OrganisationManagementResponse>> ManagementAsync(string slug, Guid id, CancellationToken ct)
    {
        var standing = await representatives.StandingAsync(accessor.HttpContext?.User ?? new ClaimsPrincipal(), ct);
        var managed = await organisations.ManagementAsync(slug, new Representative(id, standing.Refusal), ct);
        return !managed.IsSuccess ? managed.Error!
            : managed.Value.IsRepresentative ? OrganisationMapping.Map(managed.Value) with { RequiredFrom = standing.InForce ? null : standing.From }
            : OrganisationMapping.Map(managed.Value);
    }

    /// <summary>
    /// The member as somebody who speaks for an organisation (design 6.2): the account, and why this session may not, when it may not.
    /// The one place the two modules meet: Identity says what the session proves, Appeals who represents what.
    /// </summary>
    public async Task<Representative> RepresentativeAsync(ClaimsPrincipal user, CancellationToken ct) =>
        new(user.UserId()!.Value, (await representatives.StandingAsync(user, ct)).Refusal);

    private async Task<Representative> RepresentativeAsync(Guid id, CancellationToken ct) =>
        new(id, (await representatives.StandingAsync(accessor.HttpContext?.User ?? new ClaimsPrincipal(), ct)).Refusal);

    public async Task<Result<IReadOnlyList<MyBillOrganisationResponse>>> MineOnBillAsync(string number, CancellationToken ct) =>
        await MemberAsync() is { } id
            ? Map(await organisations.MineOnBillAsync(number, await RepresentativeAsync(id, ct), ct), list => (IReadOnlyList<MyBillOrganisationResponse>)list.Select(OrganisationMapping.Map).ToList())
            : Refused();

    /// <summary>
    /// The organisation's invitation code for its representatives (design 8.14.14, stage B), composed by the host: the Appeals
    /// module says whether the caller represents the organisation, whether it is active and which bills it has public statements
    /// on; the Identity module keeps the code, which knows only the organisation's id. <paramref name="replace"/> makes a new
    /// code (the write <c>POST …/invitation/replace</c>, sent only from the browser). Nothing here is logged.
    /// </summary>
    public async Task<Result<OrganisationInvitationResponse>> InvitationAsync(string slug, bool replace, CancellationToken ct)
    {
        if (await MemberAsync() is not { } userId)
        {
            return Refused();
        }

        var who = await RepresentativeAsync(userId, ct);
        var access = await organisations.CodeAccessAsync(slug, who.UserId, ct);
        if (!access.IsSuccess)
        {
            return access.Error!;
        }

        if (replace && who.Refusal is { } refusal)
        {
            return Error.Forbidden(refusal);
        }

        var a = access.Value!;
        var code = replace
            ? await codes.ReplaceAsync(a.OrganisationId, a.Active, ct)
            : await codes.ForOrganisationAsync(a.OrganisationId, a.Active, userId, ct);
        if (!code.IsSuccess)
        {
            return code.Error!;
        }

        var c = code.Value!;
        var link = c.Code is null ? null : InvitationMapping.Link(c.Code);
        IReadOnlyList<OrganisationBillLinkResponse> bills = link is null
            ? []
            : a.Bills
                .Where(b => LandingPath.Accept("/seimas/" + b.Number) is not null)
                .Select(b => new OrganisationBillLinkResponse(AppealMapping.Map(b), LandingPath.ShareLink(c.Code, "/seimas/" + b.Number)))
                .ToList();
        return new OrganisationInvitationResponse(c.Code, link, c.Completed, c.Usable, c.On, c.OffWithOrganisation, bills, c.On ? null : AppealMapping.Contact(configuration));
    }

    public async Task<Result<OrganisationModerationResponse>> QueueAsync(CancellationToken ct) =>
        await IsModeratorAsync() ? OrganisationMapping.Map(await moderation.QueueAsync(ct)) : Forbidden;

    public async Task<Result<HiddenOrganisationsResponse>> HiddenAsync(CancellationToken ct) =>
        await IsModeratorAsync() ? OrganisationMapping.Map(await moderation.HiddenAsync(ct)) : Forbidden;

    public async Task<Result<IReadOnlyList<QueueStatementResponse>>> ModerationOnBillAsync(string number, CancellationToken ct) =>
        await IsModeratorAsync()
            ? Map(await moderation.OnBillAsync(number, ct), list => (IReadOnlyList<QueueStatementResponse>)list.Select(OrganisationMapping.Map).ToList())
            : Forbidden;

    public async Task<Result<AuthorViewResponse>> StatementWriterAsync(Guid statementId, CancellationToken ct) =>
        await IsModeratorAsync() ? Map(await moderation.WriterOfStatementAsync(statementId, ct), AppealMapping.Map) : Forbidden;

    private Task<bool> IsModeratorAsync() => ServerStaff.IsAllowedAsync(accessor, Policies.Moderator);

    private Guid? UserId => accessor.HttpContext?.User.UserId();

    private async Task<Guid?> MemberAsync() =>
        UserId is { } id && await ServerStaff.IsAllowedAsync(accessor, Policies.Member) ? id : null;

    private Error Refused() => UserId is null ? SignInRequired : Forbidden;

    private static Result<TOut> Map<TIn, TOut>(Result<TIn> result, Func<TIn, TOut> map) => result.IsSuccess ? map(result.Value) : result.Error!;
}

/// <summary>
/// Server-side <see cref="IOrganisationsApi"/> (design 3.1): the server-rendered pages and the prerendered islands read through
/// <see cref="OrganisationReads"/> in-process, as the signed-in person of the current request; every write is sent by the
/// browser over HTTP (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerOrganisationsApi(OrganisationReads reads, ErrorMapper errors) : IOrganisationsApi
{
    public async Task<ApiResult<OrganisationInvitationResponse>> GetInvitationAsync(string slug, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.InvitationAsync(slug, replace: false, cancellationToken));

    public Task<ApiResult<OrganisationInvitationResponse>> ReplaceInvitationAsync(string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public async Task<ApiResult<OrganisationListResponse>> GetOrganisationsAsync(string? search = null, bool mine = false, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ListAsync(search, mine, cancellationToken));

    public async Task<ApiResult<OrganisationProfileResponse>> GetProfileAsync(string slug, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ProfileAsync(slug, cancellationToken));

    public async Task<ApiResult<BillStatementsResponse>> GetOnBillAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.OnBillAsync(number, cancellationToken));

    public Task<ApiResult<OrganisationCreatedResponse>> RegisterAsync(OrganisationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public Task<ApiResult> ChangeAsync(string slug, OrganisationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public async Task<ApiResult<IReadOnlyList<MyOrganisationResponse>>> GetMineAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MineAsync(cancellationToken));

    public async Task<ApiResult<OrganisationManagementResponse>> GetManagementAsync(string slug, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ManagementAsync(slug, cancellationToken));

    public Task<ApiResult> SendCodeAsync(string slug, ConfirmationCodeRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public Task<ApiResult> ConfirmAsync(string slug, ConfirmationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public Task<ApiResult<InviteCreatedResponse>> CreateInviteAsync(string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public Task<ApiResult<InviteResponse>> GetInviteAsync(string token, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public Task<ApiResult<InviteAcceptedResponse>> AcceptInviteAsync(string token, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public Task<ApiResult> RemoveRepresentativeAsync(string slug, Guid representativeId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public Task<ApiResult> LeaveAsync(string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public Task<ApiResult> CloseAsync(string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public async Task<ApiResult<IReadOnlyList<MyBillOrganisationResponse>>> GetMineOnBillAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.MineOnBillAsync(number, cancellationToken));

    public Task<ApiResult<StatementSavedResponse>> SaveStatementAsync(string number, string slug, OrganisationStatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();

    public Task<ApiResult> WithdrawStatementAsync(string number, string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationsApi>();
}

/// <summary>Server-side <see cref="IOrganisationModerationApi"/>, for the prerendered moderation pages: <see cref="OrganisationReads"/>, which applies the policy.</summary>
internal sealed class ServerOrganisationModerationApi(OrganisationReads reads, ErrorMapper errors) : IOrganisationModerationApi
{
    public async Task<ApiResult<OrganisationModerationResponse>> GetQueueAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.QueueAsync(cancellationToken));

    public async Task<ApiResult<IReadOnlyList<QueueStatementResponse>>> GetOnBillAsync(string number, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ModerationOnBillAsync(number, cancellationToken));

    public async Task<ApiResult<HiddenOrganisationsResponse>> GetHiddenAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.HiddenAsync(cancellationToken));

    public Task<ApiResult> KeepAsync(Guid organisationId, ModerationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> BlockAsync(Guid organisationId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> UnblockAsync(Guid organisationId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> ConfirmAsync(Guid organisationId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> UnconfirmAsync(Guid organisationId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> KeepOutOfSummariesAsync(Guid organisationId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> ReturnToSummariesAsync(Guid organisationId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> PublishStatementAsync(Guid statementId, ModerationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> KeepStatementAsync(Guid statementId, ModerationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> HideStatementAsync(Guid statementId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public Task<ApiResult> RestoreStatementAsync(Guid statementId, StatementRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();

    public async Task<ApiResult<AuthorViewResponse>> GetWriterAsync(Guid statementId, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.StatementWriterAsync(statementId, cancellationToken));

    public Task<ApiResult<RestrictionCreatedResponse>> RestrictWriterAsync(Guid statementId, RestrictionRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IOrganisationModerationApi>();
}
