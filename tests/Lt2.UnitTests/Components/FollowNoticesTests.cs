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

    private IRenderedComponent<FollowList> List(PhoneNoticeKinds? phone, bool on = true)
    {
        Holds(new NoticeSettingsResponse(true, true, Phone: phone));
        return Render<FollowList>(p => p.Add(l => l.PhonesOn, on));
    }

    /// <summary>What the server holds from now on.</summary>
    private void Holds(NoticeSettingsResponse now) => _api.On("GetNoticesAsync", ApiResult<NoticeSettingsResponse>.Ok(now));

    /// <summary>The change the list sent last.</summary>
    private NoticeSettingsRequest Sent() => (NoticeSettingsRequest)_api.Arguments[_api.Calls.LastIndexOf("SetNoticesAsync")][0]!;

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

    /// <summary>The tick pressed is all that is sent, and the list then shows what the server holds, also what changed elsewhere meanwhile.</summary>
    [Fact]
    public void One_tick_sends_itself_alone_and_the_list_shows_what_holds_after_it()
    {
        var list = List(new PhoneNoticeKinds());

        // The emails were stopped by their link while this page was open (design 8.24.1).
        Holds(new NoticeSettingsResponse(false, false, false, false, false, false, false, NewProposals: false, Phone: new PhoneNoticeKinds(Voted: false)));
        list.Find("#phone-notice-voted").Change(false);
        Sent().ShouldBe(new NoticeSettingsRequest { Phone = new PhoneNoticesChange(Voted: false) });
        list.WaitForAssertion(() => list.FindAll("#follow-notices input[id^=notice-]").ShouldAllBe(i => !i.HasAttribute("checked")));
        list.Find("#phone-notice-voted").HasAttribute("checked").ShouldBeFalse();
        list.Find("#phone-notice-planned").HasAttribute("checked").ShouldBeTrue();

        list.Find("#notice-planned").Change(true);
        Sent().ShouldBe(new NoticeSettingsRequest { Planned = true });
    }

    [Fact]
    public void Where_what_holds_cannot_be_read_again_the_list_shows_the_tick_as_saved()
    {
        var list = List(new PhoneNoticeKinds());
        _api.On("GetNoticesAsync", ApiResult<NoticeSettingsResponse>.Fail(new ApiProblem { Status = 503 }));
        list.Find("#phone-notice-comments").Change(false);
        list.WaitForAssertion(() => list.Find("#phone-notice-comments").HasAttribute("checked").ShouldBeFalse());
        list.Find("#notice-comments").HasAttribute("checked").ShouldBeTrue();
        list.Find("#phone-notice-voted").HasAttribute("checked").ShouldBeTrue();
    }

    /// <summary>Owner, 2026-12-31: the phone's choices are there only while notifications are on, and come and go with them.</summary>
    [Fact]
    public void The_phone_column_is_there_only_while_notifications_are_on_in_some_device()
    {
        var list = List(new PhoneNoticeKinds(Voted: false), on: false);
        list.FindAll("#follow-notices thead th").Count.ShouldBe(2);
        list.FindAll("[id^=phone-notice-], #notice-phones").ShouldBeEmpty();

        list.Render(p => p.Add(l => l.PhonesOn, true));
        list.FindAll("[id^=phone-notice-]").Count.ShouldBe(8);
        list.Find("#phone-notice-voted").HasAttribute("checked").ShouldBeFalse("what was chosen before is kept");

        list.Render(p => p.Add(l => l.PhonesOn, false));
        list.FindAll("[id^=phone-notice-], #notice-phones").ShouldBeEmpty();
    }

    [Fact]
    public void Where_the_site_offers_no_phone_notifications_there_is_no_phone_column()
    {
        var list = List(null);
        list.FindAll("#follow-notices thead th").Count.ShouldBe(2);
        list.FindAll("[id^=phone-notice-], #notice-phones").ShouldBeEmpty();
        list.Find("#notice-voted").Change(false);
        Sent().Phone.ShouldBeNull("the choices are left as they are");
    }
}
