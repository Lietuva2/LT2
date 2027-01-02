using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>Design 8.11.9: "Žymos" on "Ką seku": a tag is typed and chosen from those there are, or taken from the suggested ones.</summary>
public sealed class TagFollowsTests : BunitContext
{
    private static readonly TagResponse Family = new("šeima", 45);
    private static readonly TagResponse Support = new("parama_šeimai", 60);
    private static readonly TagResponse Taxes = new("mokesčiai", 69);

    private readonly ApiFake _api;

    public TagFollowsTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        var follows = System.Reflection.DispatchProxy.Create<IFollowsApi, ApiFake>();
        _api = (ApiFake)(object)follows;
        _api.On("FollowTagAsync", ApiResult.Ok());
        _api.On("UnfollowTagAsync", ApiResult.Ok());
        Services.AddSingleton(follows);
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private void Holds(TagResponse[] followed, TagResponse[] suggested) =>
        _api.On("GetTagsAsync", ApiResult<MyTagsResponse>.Ok(new MyTagsResponse(followed, suggested, [Taxes, Support, Family])));

    private static List<string> Listed(IRenderedComponent<TagFollows> tags) => tags.FindAll("#tag-list .suggest__item span:first-child").Select(s => s.TextContent).ToList();

    private string Sent(string call) => (string)_api.Arguments[_api.Calls.LastIndexOf(call)][0]!;

    [Fact]
    public void What_is_typed_finds_tags_without_Lithuanian_letters_and_Enter_follows_the_marked_one()
    {
        Holds([], [Taxes]);
        var tags = Render<TagFollows>();
        tags.Find("#tag-search").Input("#seim");
        Listed(tags).ShouldBe(["#šeima", "#parama_šeimai"], "the one that begins with it first");

        tags.Find("#tag-search").KeyDown("ArrowDown");
        tags.Find("#tag-option-1").GetAttribute("aria-selected").ShouldBe("true");
        Holds([Support], [Taxes]);
        tags.Find("#tag-search").KeyDown("Enter");
        tags.WaitForAssertion(() => tags.Find("#follows-tags").TextContent.ShouldContain("#parama_šeimai"));
        Sent("FollowTagAsync").ShouldBe("parama_šeimai");
        tags.Find("#tag-search").GetAttribute("value").ShouldBeNullOrEmpty();

        tags.Find("#tag-search").Input("parama");
        tags.Find("#tag-hint").TextContent.ShouldBe("Šią žymą jau sekate.");
        tags.Find("#tag-search").Input("kosmosas");
        tags.Find("#tag-hint").TextContent.ShouldBe("Tokios žymos neturi nė vienas projektas.");
    }

    [Fact]
    public void A_suggested_tag_is_followed_by_a_press_and_stands_though_the_list_cannot_be_read_again()
    {
        Holds([], [Family, Taxes]);
        var tags = Render<TagFollows>();
        tags.FindAll("#follows-tags").ShouldBeEmpty();
        _api.On("GetTagsAsync", ApiResult<MyTagsResponse>.Fail(new ApiProblem { Status = 503 }));
        tags.Find("#tags-suggested button").Click();
        tags.WaitForAssertion(() => tags.Find("#follows-tags a").TextContent.ShouldBe("#šeima"));
        tags.FindAll("#tags-suggested button").ShouldHaveSingleItem().TextContent.ShouldBe("+ #mokesčiai");

        tags.Find("#follows-tags button").Click();
        tags.WaitForAssertion(() => tags.FindAll("#follows-tags").ShouldBeEmpty());
        Sent("UnfollowTagAsync").ShouldBe("šeima");
    }

    [Fact]
    public void A_refused_follow_is_said_and_changes_nothing()
    {
        Holds([], [Family]);
        _api.On("FollowTagAsync", ApiResult.Fail(new ApiProblem { Status = 404, Code = "tag.unknown", Detail = "Tokios žymos nebeturi nė vienas projektas." }));
        var tags = Render<TagFollows>();
        tags.Find("#tags-suggested button").Click();
        tags.WaitForAssertion(() => tags.Markup.ShouldContain("nebeturi nė vienas projektas"));
        tags.FindAll("#follows-tags").ShouldBeEmpty();
    }
}
