using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Activity;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>Design 8.35.5: "Man neaktualu" on a suggested bill, undone by the same button; a refusal leaves it as it was.</summary>
public sealed class NotForMeTests : BunitContext
{
    private readonly ApiFake _news;

    public NotForMeTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        var api = DispatchProxy.Create<IMyNewsApi, ApiFake>();
        Services.AddSingleton(api);
        _news = (ApiFake)(object)api;
        JSInterop.Mode = JSRuntimeMode.Loose;
        AddAuthorization().SetAuthorized("ruta.mockute@pavyzdys.test");
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    private static void Says(IRenderedComponent<NotForMe> mark, bool hidden) => mark.WaitForAssertion(() =>
    {
        var button = mark.Find("button");
        button.HasAttribute("disabled").ShouldBeFalse();
        button.TextContent.ShouldBe(hidden ? "Atšaukti" : "Man neaktualu");
        button.GetAttribute("aria-label").ShouldBe((hidden ? "Atšaukti" : "Man neaktualu") + ": Pataisa");
        mark.Find("[role=status]").TextContent.ShouldBe(hidden ? "Šio projekto nebesiūlysime." : "");
        mark.FindAll(".not-for-me--hidden").Count.ShouldBe(hidden ? 1 : 0);
    });

    [Fact]
    public void A_press_hides_the_bill_and_the_next_takes_it_back()
    {
        _news.On("HideSimilarAsync", ApiResult.Ok());
        _news.On("ShowSimilarAsync", ApiResult.Ok());
        var mark = Render<NotForMe>(p => p.Add(c => c.Number, "XVP-0412").Add(c => c.Title, "Pataisa"));
        Says(mark, false);

        mark.Find("button").Click();
        Says(mark, true);
        mark.Find("button").Click();
        Says(mark, false);
        _news.Calls.ShouldBe(["HideSimilarAsync", "ShowSimilarAsync"]);
    }

    [Fact]
    public void A_second_press_while_the_first_is_sent_does_nothing()
    {
        var sent = new TaskCompletionSource<ApiResult>();
        _news.OnTask("HideSimilarAsync", sent.Task);
        var mark = Render<NotForMe>(p => p.Add(c => c.Number, "XVP-0412").Add(c => c.Title, "Pataisa"));

        mark.Find("button").Click();
        mark.Find("button").Click();
        sent.SetResult(ApiResult.Ok());
        Says(mark, true);
        _news.Calls.ShouldBe(["HideSimilarAsync"]);
    }

    [Fact]
    public void What_the_server_did_not_take_is_not_hidden()
    {
        _news.OnTask("HideSimilarAsync", Task.FromException<ApiResult>(new HttpRequestException("No connection.")));
        var mark = Render<NotForMe>(p => p.Add(c => c.Number, "XVP-0412").Add(c => c.Title, "Pataisa"));

        mark.Find("button").Click();
        mark.WaitForAssertion(() => mark.Find(".note[role=alert]").TextContent.ShouldNotBeEmpty());
        Says(mark, false);
    }
}
