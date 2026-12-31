using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Organisations;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Lt2.Web.Client.Organisations;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// A side pressed on a bill's page (design 8.12.1, owner 2026-11-17: without reloading the page) brings every island up to date
/// with the fewest requests: the write, the bill's public answer and the person's own answer, each read once for all the islands
/// (<see cref="MyBillState"/>), and only what neither of them carries. The arguments rebuild a column that shows only its first
/// page from the record; the follow button learns of the follow a first side made from the person's own answer; the
/// organisations' statements read only the public part a side moves.
/// </summary>
public sealed class SideRequestsTests : BunitContext
{
    private const string Bill = "XVP-0412";
    private static readonly Guid First = Guid.Parse("0193a1b2-0000-7000-8000-00000000000a");
    private static readonly Guid Second = Guid.Parse("0193a1b2-0000-7000-8000-00000000000b");
    private static readonly Guid Third = Guid.Parse("0193a1b2-0000-7000-8000-00000000000c");
    private static readonly Guid Against = Guid.Parse("0193a1b2-0000-7000-8000-00000000000d");

    private readonly List<ApiFake> _fakes = [];
    private readonly ApiFake _appeals;
    private readonly ApiFake _follows;
    private readonly ApiFake _organisations;

    public SideRequestsTests()
    {
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        _appeals = Add<IAppealsApi>();
        _follows = Add<IFollowsApi>();
        _organisations = Add<IOrganisationsApi>();
        Add<IModerationApi>();
        Add<IOrganisationModerationApi>();
        Add<IMyBillsApi>();
        Add<Lt2.Api.Contracts.Me.IIdentityConfirmationApi>();
        Add<Lt2.Api.Contracts.Me.IProfilesApi>();
        Add<Lt2.Api.Contracts.Auth.IAuthApi>();
        Add<Lt2.Api.Contracts.Digests.IDigestsApi>();
        var (comments, commentModeration) = CommentFakes.Add(Services);
        _fakes.Add(comments);
        _fakes.Add(commentModeration);
        _fakes.Add(MeFakes.Add(Services));
        AddAuthorization().SetAuthorized("narys@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));

        ReasonFakes.Serve(_appeals, Bill, Reason(First, "for", 3), Reason(Second, "for", 2), Reason(Third, "for", 1), Reason(Against, "against", 1));
        _appeals.OnEach("GetMineAsync", Mine(null, following: false), Mine("for", following: true));
        _appeals.On("GetMyRestrictionAsync", ApiResult<MyRestrictionResponse>.Ok(new MyRestrictionResponse(false, null, null)));
        _appeals.On("TakePositionAsync", ApiResult.Ok());
        _follows.On("GetFollowingAsync", ApiResult<FollowingResponse>.Ok(new FollowingResponse(false)));

        // One statement with a goal ("Organizacijos siekiamas šios pusės dalyvių skaičius: {N} · dabar: {n}"), whose number a side moves.
        _organisations.On("GetOnBillAsync", ApiResult<BillStatementsResponse>.Ok(new BillStatementsResponse(Bill, true,
        [
            new BillStatementResponse(Guid.NewGuid(), "pavyzdys", "Pavyzdžio asociacija", new OrganisationLabelResponse(null, null),
                new StatementResponse(Guid.NewGuid(), "for", "Pritariame.", null, null, 100, 1, DateTimeOffset.UnixEpoch, null, "published")),
        ])));
        _organisations.On("GetMineOnBillAsync", ApiResult<IReadOnlyList<MyBillOrganisationResponse>>.Ok([]));
    }

    /// <summary>
    /// A first side on a bill whose arguments show only their first page: three requests in all (the write, the bill's public
    /// answer, the person's own answer) and the statements' public list, where six to eight went before (each side's arguments,
    /// the follow, the organisations' own part). Every island shows the new state.
    /// </summary>
    [Fact]
    public void A_first_side_pressed_reads_the_record_and_the_persons_answer_once_for_every_island_and_nothing_they_carry()
    {
        var (picker, follow, reasons, statements) = RenderPage();
        var before = Snapshot();

        picker.Find("#side-for").Click();

        follow.WaitForAssertion(() => follow.Find("#follow-toggle-bill").GetAttribute("aria-pressed").ShouldBe("true"));
        picker.Find("#side-for").GetAttribute("aria-pressed").ShouldBe("true");
        follow.Find("#followers-count").TextContent.ShouldBe("Sekėjai: 3", "the first side followed the bill");
        reasons.FindAll("#reasons-for .said").Select(s => s.Id).ShouldBe([$"reason-{First}", $"reason-{Second}"]);
        statements.Markup.ShouldContain("Pritariame.");
        Since(before).ShouldBe(["TakePositionAsync", "GetRecordAsync", "GetMineAsync", "GetOnBillAsync"], ignoreOrder: true);
    }

    /// <summary>
    /// A column grown by "Rodyti daugiau argumentų" reads its pages again after a side (they are not in the record); the other
    /// side's column, showing its first page only, is the record's.
    /// </summary>
    [Fact]
    public void A_side_pressed_reads_again_only_the_column_grown_beyond_its_first_page()
    {
        var (picker, follow, reasons, _) = RenderPage();
        reasons.Find("#reasons-more-for").Click();
        reasons.WaitForAssertion(() => reasons.FindAll("#reasons-for .said").Count.ShouldBe(3));
        var before = Snapshot();

        picker.Find("#side-for").Click();

        follow.WaitForAssertion(() => follow.Find("#follow-toggle-bill").GetAttribute("aria-pressed").ShouldBe("true"));
        reasons.FindAll("#reasons-for .said").Count.ShouldBe(3, "the column keeps what it showed");
        var calls = Since(before);
        calls.Count(c => c == "GetReasonsAsync").ShouldBe(1);
        var sides = _appeals.Calls.Select((call, i) => (call, i)).Skip(before[_appeals])
            .Where(c => c.call == "GetReasonsAsync").Select(c => (string)_appeals.Arguments[c.i][1]!);
        sides.ShouldBe(["for"]);
        calls.ShouldNotContain("GetReasonAsync");
    }

    /// <summary>
    /// A pinned argument (a link to it, design 8.12.1) the record's first page brings is not read on its own again; one outside
    /// it is.
    /// </summary>
    [Theory]
    [InlineData("0193a1b2-0000-7000-8000-00000000000a", 0)]
    [InlineData("0193a1b2-0000-7000-8000-00000000000c", 1)]
    public void A_pinned_argument_is_read_on_its_own_after_a_side_only_when_the_pages_read_do_not_bring_it(string linked, int reads)
    {
        var (picker, follow, reasons, _) = RenderPage(Guid.Parse(linked));
        reasons.Find($"#reason-{linked}").ShouldNotBeNull();
        var before = Snapshot();

        picker.Find("#side-for").Click();

        follow.WaitForAssertion(() => follow.Find("#follow-toggle-bill").GetAttribute("aria-pressed").ShouldBe("true"));
        reasons.Find($"#reason-{linked}").ShouldNotBeNull("a pinned argument stays");
        Since(before).Count(c => c == "GetReasonAsync").ShouldBe(reads);
    }

    private (IRenderedComponent<BillSides> Picker, IRenderedComponent<FollowButton> Follow, IRenderedComponent<RecordReasons> Reasons, IRenderedComponent<OrganisationPositions> Statements) RenderPage(Guid? linked = null)
    {
        var picker = Render<BillSides>(p => p.Add(c => c.Number, Bill).Add(c => c.Status, "open").Add(c => c.Counts, new SideCountsResponse(0, 0, 0, 0))
            .Add(c => c.Threshold, new ThresholdResponse(100, "default", null, 0, false, false)));
        var follow = Render<FollowButton>(p => p.Add(c => c.Kind, "bill").Add(c => c.Key, Bill).Add(c => c.Followers, 2));
        var reasons = Render<RecordReasons>(p => p.Add(c => c.Number, Bill).Add(c => c.LinkedReason, linked));
        Render<BillSidesAgain>(p => p.Add(c => c.Number, Bill).Add(c => c.Counts, new SideCountsResponse(0, 0, 0, 0)));
        Render<DateFlagForm>(p => p.Add(c => c.Number, Bill));
        var statements = Render<OrganisationPositions>(p => p.Add(c => c.Number, Bill));
        follow.Find("#follow-toggle-bill").GetAttribute("aria-pressed").ShouldBe("false");
        return (picker, follow, reasons, statements);
    }

    private ApiFake Add<T>()
        where T : class
    {
        var api = DispatchProxy.Create<T, ApiFake>();
        Services.AddSingleton(api);
        var fake = (ApiFake)(object)api;
        _fakes.Add(fake);
        return fake;
    }

    private Dictionary<ApiFake, int> Snapshot() => _fakes.ToDictionary(f => f, f => f.Calls.Count);

    /// <summary>Every request any island made since <paramref name="before"/>.</summary>
    private List<string> Since(Dictionary<ApiFake, int> before) => _fakes.SelectMany(f => f.Calls.Skip(before[f])).ToList();

    private static ApiResult<MyBillRecordResponse> Mine(string? side, bool following) =>
        ApiResult<MyBillRecordResponse>.Ok(new MyBillRecordResponse(side, [], null, [], null, true) { Following = following });

    private static ReasonResponse Reason(Guid id, string side, int marks) =>
        new(id, side, "Argumentas " + id.ToString()[^1], "Rūta Mockutė", marks, "published", DateTimeOffset.UnixEpoch);
}
