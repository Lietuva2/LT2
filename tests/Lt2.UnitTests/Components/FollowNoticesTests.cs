using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.34.1 (owner, 2026-12-29): one list says what comes by email and what to the phone. Every kind has
/// both (the owner, the same day), and one tick changes nothing of the other's.
/// </summary>
public sealed class FollowNoticesTests : BunitContext
{
    private readonly ApiFake _api;

    public FollowNoticesTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        var follows = System.Reflection.DispatchProxy.Create<IFollowsApi, ApiFake>();
        _api = (ApiFake)(object)follows;
        _api.On("GetMineAsync", ApiResult<MyFollowsResponse>.Ok(new MyFollowsResponse([], [], [], [])));
        _api.On("SetNoticesAsync", ApiResult.Ok());
        Services.AddSingleton(follows);
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<FollowList> List(PhoneNoticeKinds? phone)
    {
        _api.On("GetNoticesAsync", ApiResult<NoticeSettingsResponse>.Ok(new NoticeSettingsResponse(true, true, Phone: phone)));
        return Render<FollowList>();
    }

    [Fact]
    public void Each_kind_has_a_tick_for_emails_and_one_for_the_phone()
    {
        var list = List(new PhoneNoticeKinds(Voted: false));
        list.FindAll("#follow-notices thead th").Select(h => h.TextContent).ShouldBe(["Naujiena", "Laiškai", "Telefonas"]);
        list.FindAll("#follow-notices input[id^=notice-]").Select(i => i.Id).ShouldBe(
            ["notice-planned", "notice-voted", "notice-new-proposals", "notice-responses", "notice-statements", "notice-members", "notice-comments", "notice-proposals"]);
        list.FindAll("#follow-notices input[id^=phone-notice-]").Select(i => (i.Id, i.HasAttribute("checked"))).ShouldBe(
            [("phone-notice-planned", true), ("phone-notice-voted", false), ("phone-notice-new-proposals", true), ("phone-notice-responses", true),
             ("phone-notice-statements", true), ("phone-notice-members", true), ("phone-notice-comments", true), ("phone-notice-proposals", true)]);
        list.Find("#phone-notice-voted").GetAttribute("aria-label").ShouldBe("Telefonas: Kai Seimas balsuoja dėl sekamo projekto");
        list.Find("#notice-phones a").GetAttribute("href").ShouldBe("/paskyra/sekimas#phone-notices");
    }

    [Fact]
    public void A_phones_tick_leaves_the_emails_one_as_it_is_and_the_other_way_round()
    {
        var list = List(new PhoneNoticeKinds());
        list.Find("#phone-notice-voted").Change(false);
        var sent = (NoticeSettingsRequest)_api.Arguments[^1][0]!;
        sent.Voted.ShouldBeTrue();
        sent.Phone.ShouldBe(new PhoneNoticeKinds(Voted: false));

        list.Find("#phone-notice-comments").Change(false);
        sent = (NoticeSettingsRequest)_api.Arguments[^1][0]!;
        sent.Comments.ShouldBeTrue();
        sent.Phone.ShouldBe(new PhoneNoticeKinds(Voted: false, Comments: false));

        list.Find("#notice-planned").Change(false);
        sent = (NoticeSettingsRequest)_api.Arguments[^1][0]!;
        sent.Planned.ShouldBeFalse();
        sent.Phone.ShouldBe(new PhoneNoticeKinds(Voted: false, Comments: false), "the phone's own ticks stay");
    }

    [Fact]
    public void Where_the_site_offers_no_phone_notifications_there_is_no_phone_column()
    {
        var list = List(null);
        list.FindAll("#follow-notices thead th").Count.ShouldBe(2);
        list.FindAll("[id^=phone-notice-], #notice-phones").ShouldBeEmpty();
        list.Find("#notice-voted").Change(false);
        ((NoticeSettingsRequest)_api.Arguments[^1][0]!).Phone.ShouldBeNull("the choices are left as they are");
    }
}
