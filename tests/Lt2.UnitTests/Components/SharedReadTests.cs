using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Agenda;
using Lt2.Web.Client.Appeals;
using Lt2.Web.Client.Comments;
using Lt2.Web.Client.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// The page's shared states (<see cref="MyBillState"/>, <see cref="CommentState"/>, <see cref="MyAgendaState"/>,
/// <see cref="MyAccountState"/>): a read lost on the network or timed out answers null to every island awaiting it, as a
/// refused one does, and is not kept for the page, so the next read asks again (<see cref="SharedRead"/>).
/// </summary>
public sealed class SharedReadTests : BunitContext
{
    private const string Bill = "XVP-0412";

    private readonly ApiFake _appeals;
    private readonly ApiFake _comments;
    private readonly ApiFake _bills;
    private readonly ApiFake _follows;
    private readonly ApiFake _me;

    public SharedReadTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        _appeals = Add<IAppealsApi>();
        _comments = Add<ICommentsApi>();
        _bills = Add<IMyBillsApi>();
        _follows = Add<IFollowsApi>();
        _me = Add<IMeApi>();
        Add<IModerationApi>();
        Add<ICommentModerationApi>();
    }

    public static TheoryData<string> Failures => ["unreachable", "timed out"];

    private static Task<ApiResult<T>> Failed<T>(string failure) => failure == "unreachable" ? ApiFake.Unreachable<T>() : ApiFake.TimedOut<T>();

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failed_read_of_the_persons_answer_on_a_bill_answers_null_and_the_next_read_asks_again(string failure)
    {
        var mine = new MyBillRecordResponse("for", [], null, [], null, true);
        var read = new TaskCompletionSource<ApiResult<MyBillRecordResponse>>();
        _appeals.OnEachTask("GetMineAsync", read.Task, Task.FromResult(ApiResult<MyBillRecordResponse>.Ok(mine)));
        _appeals.OnEachTask("GetMyRestrictionAsync", Failed<MyRestrictionResponse>(failure),
            Task.FromResult(ApiResult<MyRestrictionResponse>.Ok(new MyRestrictionResponse(false, null, null))));
        var state = Services.GetRequiredService<MyBillState>();

        var first = state.MineAsync(Bill);
        var second = state.MineAsync(Bill);
        ApiFake.Fail(read, failure);
        (await first).ShouldBeNull();
        (await second).ShouldBeNull("an island awaiting the same read gets the same null, no exception");
        (await state.RestrictionAsync()).ShouldBeNull();

        (await state.MineAsync(Bill)).ShouldBe(mine);
        (await state.RestrictionAsync()).ShouldNotBeNull();
        _appeals.Calls.Count(c => c == "GetMineAsync").ShouldBe(2, "one read shared, the failed one asked again");
        _appeals.Calls.Count(c => c == "GetMyRestrictionAsync").ShouldBe(2);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failed_read_of_the_persons_answer_on_comments_answers_null_and_the_next_read_asks_again(string failure)
    {
        var mine = new MyCommentsResponse(true, false, false, [], [], [], [], 0, new Dictionary<Guid, int>());
        _comments.OnEachTask("GetMineAsync", Failed<MyCommentsResponse>(failure), Task.FromResult(ApiResult<MyCommentsResponse>.Ok(mine)));
        var state = Services.GetRequiredService<CommentState>();

        (await state.MineAsync(Bill)).ShouldBeNull();
        (await state.MineAsync(Bill)).ShouldBe(mine);
        _comments.Calls.Count(c => c == "GetMineAsync").ShouldBe(2);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failed_read_of_the_members_agenda_answers_null_and_the_next_read_asks_again(string failure)
    {
        var answer = new MyBillsResponse([new MyBillResponse(Bill, "for", true)], true);
        _bills.OnEachTask("GetAsync", Failed<MyBillsResponse>(failure), Task.FromResult(ApiResult<MyBillsResponse>.Ok(answer)));
        _follows.OnEachTask("GetMineAsync", Failed<MyFollowsResponse>(failure), Failed<MyFollowsResponse>(failure),
            Task.FromResult(ApiResult<MyFollowsResponse>.Ok(new MyFollowsResponse([], [], []))));
        var state = Services.GetRequiredService<MyAgendaState>();

        (await state.MineAsync([Bill])).ShouldBeNull();
        (await state.PanelAsync([Bill])).ShouldBeNull();
        (await state.FollowedAsync()).ShouldBeNull("\"Tik mano\" says the answer failed, as for a refusal");

        (await state.MineAsync([Bill]))!.Bills[Bill].Side.ShouldBe("for");
        (await state.PanelAsync([Bill])).ShouldBe([]);
        _bills.Calls.Count(c => c == "GetAsync").ShouldBe(2);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failed_read_after_a_members_action_keeps_the_answer_before_it(string failure)
    {
        var answer = new MyBillsResponse([new MyBillResponse(Bill, "for", true)], true);
        _bills.OnEachTask("GetAsync", Task.FromResult(ApiResult<MyBillsResponse>.Ok(answer)), Failed<MyBillsResponse>(failure));
        var state = Services.GetRequiredService<MyAgendaState>();
        var told = 0;
        state.Changed += () => told++;
        (await state.MineAsync([Bill])).ShouldNotBeNull();

        await state.RefreshAsync();

        told.ShouldBe(1);
        (await state.MineAsync([Bill]))!.Bills[Bill].Side.ShouldBe("for");
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failed_read_of_the_account_answers_null_and_the_next_read_asks_again(string failure)
    {
        _me.OnEachTask("GetAsync", Failed<MeResponse>(failure), Task.FromResult(ApiResult<MeResponse>.Ok(MeFakes.MpAccount)));
        var state = Services.GetRequiredService<MyAccountState>();

        (await state.IsMpAccountAsync(interactive: true)).ShouldBeFalse();
        (await state.IsMpAccountAsync(interactive: true)).ShouldBeTrue();
        _me.Calls.Count(c => c == "GetAsync").ShouldBe(2);
    }

    [Fact]
    public void A_shared_read_is_kept_while_it_runs_and_once_it_has_an_answer_only()
    {
        SharedRead.Keeps<string>(null).ShouldBeFalse();
        SharedRead.Keeps(new TaskCompletionSource<string?>().Task).ShouldBeTrue("still going: the next island awaits the same read");
        SharedRead.Keeps(Task.FromResult<string?>("answer")).ShouldBeTrue();
        SharedRead.Keeps(Task.FromResult<string?>(null)).ShouldBeFalse();
        SharedRead.Keeps(Task.FromException<string?>(new InvalidOperationException())).ShouldBeFalse();
        SharedRead.Keeps(Task.FromCanceled<string?>(new CancellationToken(canceled: true))).ShouldBeFalse();
    }

    private ApiFake Add<TApi>()
        where TApi : class
    {
        var api = DispatchProxy.Create<TApi, ApiFake>();
        Services.AddSingleton(api);
        return (ApiFake)(object)api;
    }
}
