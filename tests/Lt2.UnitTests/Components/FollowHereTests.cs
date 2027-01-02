using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Activity;
using Lt2.Web.Client.Agenda;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.35.1: "Sekti" on an active bill's entry. What the server confirmed stands on the button and in the page's other islands, whatever
/// becomes of reading the answers again.
/// </summary>
public sealed class FollowHereTests : BunitContext
{
    private const string Bill = "XVP-0412";

    private readonly ApiFake _follows;
    private readonly ApiFake _bills;

    public FollowHereTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        _follows = Add<IFollowsApi>();
        _bills = Add<IMyBillsApi>();
        Add<IMeApi>();
        JSInterop.Mode = JSRuntimeMode.Loose;
        AddAuthorization().SetAuthorized("ruta.mockute@pavyzdys.test");
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        _follows.On("FollowBillAsync", ApiResult.Ok());
        _follows.On("UnfollowBillAsync", ApiResult.Ok());
    }

    private ApiFake Add<T>()
        where T : class
    {
        var api = DispatchProxy.Create<T, ApiFake>();
        Services.AddSingleton(api);
        return (ApiFake)(object)api;
    }

    private static ApiResult<MyBillsResponse> Mine(bool following, string? side = null) =>
        ApiResult<MyBillsResponse>.Ok(new MyBillsResponse([new MyBillResponse(Bill, side, following)], true));

    private IRenderedComponent<FollowHere> Button() => Render<FollowHere>(p => p.Add(c => c.Number, Bill).Add(c => c.Title, "Pataisa"));

    private static void Says(IRenderedComponent<FollowHere> here, bool following) => here.WaitForAssertion(() =>
    {
        var button = here.Find("button");
        button.HasAttribute("disabled").ShouldBeFalse();
        button.TextContent.ShouldBe(following ? "Nebesekti" : "Sekti");
        button.GetAttribute("aria-pressed").ShouldBe(following ? "true" : "false");
        button.GetAttribute("aria-label").ShouldBe((following ? "Nebesekti" : "Sekti") + ": Pataisa");
    });

    [Theory]
    [InlineData("unreachable")]
    [InlineData("timed out")]
    public async Task A_press_stands_though_the_answers_cannot_be_read_again(string failure)
    {
        var lost = failure == "unreachable" ? ApiFake.Unreachable<MyBillsResponse>() : ApiFake.TimedOut<MyBillsResponse>();
        _bills.OnEachTask("GetAsync", Task.FromResult(Mine(false)), lost);
        var here = Button();
        Says(here, false);

        here.Find("button").Click();
        Says(here, true);
        (await Services.GetRequiredService<MyAgendaState>().MineAsync(Bill))!.Bills[Bill].Following.ShouldBeTrue("as every island of the page reads it");

        // The next press goes the other way, and stands too.
        here.Find("button").Click();
        Says(here, false);
        here.Find("button").Click();
        Says(here, true);
        _follows.Calls.ShouldBe(["FollowBillAsync", "UnfollowBillAsync", "FollowBillAsync"]);
        _bills.Calls.CountOf("GetAsync").ShouldBe(4);
    }

    /// <summary>Unfollowed elsewhere meanwhile: what the server says after the press is how it is.</summary>
    [Fact]
    public async Task A_later_read_that_succeeds_replaces_what_the_press_said()
    {
        _bills.OnEachTask("GetAsync", Task.FromResult(Mine(false)), ApiFake.Unreachable<MyBillsResponse>(), Task.FromResult(Mine(false, "for")));
        var here = Button();
        Says(here, false);
        here.Find("button").Click();
        Says(here, true);

        await here.InvokeAsync(() => Services.GetRequiredService<MyAgendaState>().RefreshAsync());
        Says(here, false);
    }

    /// <summary>The page's first answer comes after the press and its own reading: it is older than both.</summary>
    [Fact]
    public void An_answer_asked_for_before_the_press_does_not_turn_it_back()
    {
        var first = new TaskCompletionSource<ApiResult<MyBillsResponse>>();
        _bills.OnEachTask("GetAsync", first.Task, Task.FromResult(Mine(true)));
        var here = Button();
        here.Find("button").Click();
        Says(here, true);

        first.SetResult(Mine(false));
        here.WaitForState(() => first.Task.IsCompleted);
        Says(here, true);
    }
}
