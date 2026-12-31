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
        _appeals.Calls.CountOf("GetMineAsync").ShouldBe(2, "one read shared, the failed one asked again");
        _appeals.Calls.CountOf("GetMyRestrictionAsync").ShouldBe(2);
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
        _comments.Calls.CountOf("GetMineAsync").ShouldBe(2);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failed_read_of_the_members_agenda_answers_null_and_the_next_read_asks_again(string failure)
    {
        var answer = new MyBillsResponse([new MyBillResponse(Bill, "for", true)], true);
        _bills.OnEachTask("GetAsync", Failed<MyBillsResponse>(failure), Task.FromResult(ApiResult<MyBillsResponse>.Ok(answer)));
        _follows.OnEachTask("GetMineAsync", Failed<MyFollowsResponse>(failure),
            Task.FromResult(ApiResult<MyFollowsResponse>.Ok(new MyFollowsResponse([], [], []))));
        var state = Services.GetRequiredService<MyAgendaState>();

        (await state.MineAsync([Bill])).ShouldBeNull();
        (await state.PanelAsync()).ShouldBeNull();

        (await state.MineAsync([Bill]))!.Bills[Bill].Side.ShouldBe("for");
        (await state.PanelAsync()).ShouldBe([]);
        _bills.Calls.CountOf("GetAsync").ShouldBe(2);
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
        _me.Calls.CountOf("GetAsync").ShouldBe(2);
    }

    /// <summary>The page's script asked for the account already (the notices under the header): the islands take its answer, once a page.</summary>
    [Fact]
    public async Task The_accounts_first_read_takes_the_scripts_answer_and_the_next_pages_asks_the_server()
    {
        var script = new ScriptAnswer(MeFakes.MpAccount);
        Services.AddScoped<IPageAccount>(_ => script);
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(MeFakes.Member));
        var state = Services.GetRequiredService<MyAccountState>();

        (await state.IsMpAccountAsync(interactive: true)).ShouldBeTrue();
        (await state.MeAsync()).ShouldBe(MeFakes.MpAccount);
        _me.Calls.ShouldBeEmpty();

        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("/projektai");
        (await state.IsMpAccountAsync(interactive: true)).ShouldBeFalse("read again for another page, and the script has nothing more");
        _me.Calls.ShouldBe(["GetAsync"]);
    }

    private sealed class ScriptAnswer(MeResponse answer) : IPageAccount
    {
        private MeResponse? _left = answer;

        public Task<MeResponse?> TakeAsync() => Task.FromResult(Interlocked.Exchange(ref _left, null));

        public Task ShowNameAsync(string name) => Task.CompletedTask;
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

    /// <summary>
    /// The person's own answer and restriction read while the server prerendered the bill's page are carried into the page once
    /// (<see cref="MyBillState.CarriedMine"/>): the islands starting in the browser take them from there and ask nothing.
    /// </summary>
    [Fact]
    public async Task The_answers_the_server_read_are_carried_once_and_the_islands_ask_nothing_again()
    {
        var mine = new MyBillRecordResponse("for", [], null, [], null, true);
        var restricted = new MyRestrictionResponse(false, null, null);
        _appeals.On("GetMineAsync", ApiResult<MyBillRecordResponse>.Ok(mine));
        _appeals.On("GetMyRestrictionAsync", ApiResult<MyRestrictionResponse>.Ok(restricted));
        var server = Services.GetRequiredService<MyBillState>();
        server.CarriedMine.ShouldBeNull("nothing read, nothing carried");
        await server.MineAsync(Bill);
        await server.RestrictionAsync();
        var carried = server.CarriedMine!;
        var carriedRestriction = server.CarriedRestriction;
        carried[Bill].ShouldBe(mine);
        carriedRestriction.ShouldBe(restricted);

        using var browser = new BunitContext();
        browser.Services.AddLt2ClientComponents();
        var appeals = DispatchProxy.Create<IAppealsApi, ApiFake>();
        browser.Services.AddSingleton(appeals);
        browser.Services.AddSingleton(DispatchProxy.Create<IModerationApi, ApiFake>());
        var state = browser.Services.GetRequiredService<MyBillState>();
        state.CarriedMine = carried;
        state.CarriedRestriction = carriedRestriction;

        (await state.MineAsync(Bill)).ShouldBe(mine);
        (await state.MineAsync(Bill)).ShouldBe(mine);
        (await state.RestrictionAsync()).ShouldBe(restricted);
        ((ApiFake)(object)appeals).Calls.ShouldBeEmpty();
    }

    /// <summary>
    /// What the server carried arrives with the page's change of address, just before it or just after: it is kept over one
    /// change and forgotten at the next, so a later page never shows it.
    /// </summary>
    [Fact]
    public async Task A_carried_answer_not_taken_is_forgotten_after_the_next_page()
    {
        var mine = new MyBillRecordResponse("for", [], null, [], null, true);
        _appeals.On("GetMineAsync", ApiResult<MyBillRecordResponse>.Ok(mine with { Side = "against" }));
        var navigation = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        var state = Services.GetRequiredService<MyBillState>();
        state.CarriedMine = new Dictionary<string, MyBillRecordResponse> { [Bill] = mine };

        navigation.NavigateTo("/seimas/" + Bill);
        (await state.MineAsync(Bill)).ShouldBe(mine, "carried just before the address changed");
        _appeals.Calls.ShouldBeEmpty();

        state.CarriedMine = new Dictionary<string, MyBillRecordResponse> { [Bill] = mine };
        navigation.NavigateTo("/projektai");
        navigation.NavigateTo("/seimas/" + Bill);
        (await state.MineAsync(Bill))!.Side.ShouldBe("against", "read again: the carried answer belonged to an earlier page");
        _appeals.Calls.ShouldBe(["GetMineAsync"]);
    }

    private ApiFake Add<TApi>()
        where TApi : class
    {
        var api = DispatchProxy.Create<TApi, ApiFake>();
        Services.AddSingleton(api);
        return (ApiFake)(object)api;
    }
}
