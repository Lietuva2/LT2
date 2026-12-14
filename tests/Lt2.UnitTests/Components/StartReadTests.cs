using Bunit;
using Lt2.Api.Contracts;
using Lt2.Web.Client;
using Lt2.Web.Client.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Lt2.UnitTests.Components;

/// <summary>
/// A read when an island starts, or an action, that is lost on the network or times out (an HttpClient timeout is a
/// cancellation) says so in the island's message instead of ending in Blazor's error bar; on the server it passes, so a read
/// stopped with its request still ends the render (<c>RequestCancellation</c>).
/// </summary>
public sealed class StartReadTests : BunitContext
{
    public StartReadTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        AddAuthorization();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IStringLocalizer<UiText> L => Services.GetRequiredService<IStringLocalizer<UiText>>();

    public static TheoryData<string> Failures => ["network", "timeout"];

    private static Exception Failure(string kind) => kind == "network"
        ? new HttpRequestException("lost")
        : new TaskCanceledException("timeout", new TimeoutException());

    [Theory]
    [MemberData(nameof(Failures))]
    public void A_start_read_that_fails_in_the_browser_answers_a_failed_call_and_says_so(string kind)
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        var island = Render<Island>(p => p.Add(i => i.Read, () => throw Failure(kind)));

        L["Error.Network"].ResourceNotFound.ShouldBeFalse();
        island.WaitForAssertion(() => island.Find("#message").TextContent.ShouldBe(L["Error.Network"].Value));
        island.Instance.Answer.ShouldNotBeNull();
        island.Instance.Answer.IsSuccess.ShouldBeFalse();
        island.Instance.Answer.Value.ShouldBeNull();
        island.Instance.Answer.Problem!.Detail.ShouldBe(L["Error.Network"].Value);
        island.Find("#value").TextContent.ShouldBe("carried");
    }

    [Fact]
    public void A_start_read_of_several_calls_that_fails_in_the_browser_answers_null_and_says_so()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        var island = Render<Island>(p => p.Add(i => i.Gathered, () => throw new HttpRequestException("lost")));

        island.WaitForAssertion(() => island.Find("#message").TextContent.ShouldBe(L["Error.Network"].Value));
        island.Instance.GatheredAnswer.ShouldBeNull();
    }

    [Fact]
    public void A_start_read_that_answers_is_passed_on_untouched()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        var island = Render<Island>(p => p.Add(i => i.Read, () => Task.FromResult(ApiResult<string>.Ok("read"))));

        island.WaitForAssertion(() => island.Find("#value").TextContent.ShouldBe("read"));
        island.Find("#message").TextContent.ShouldBeEmpty();
    }

    [Fact]
    public void On_the_server_a_failed_start_read_passes()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        Should.Throw<HttpRequestException>(() => Render<Island>(p => p.Add(i => i.Read, () => throw new HttpRequestException("lost"))));
    }

    [Fact]
    public void An_action_that_times_out_says_so_in_the_message()
    {
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        var island = Render<Island>();

        island.Find("#act").Click();

        island.WaitForAssertion(() => island.Find("#message").TextContent.ShouldBe(L["Error.Network"].Value));
    }

    /// <summary>An island that reads on start as the islands do, and has one action that times out.</summary>
    private sealed class Island : InteractiveBase<UiText>
    {
        [Parameter] public Func<Task<ApiResult<string>>>? Read { get; set; }

        [Parameter] public Func<Task<string>>? Gathered { get; set; }

        public ApiResult<string>? Answer { get; private set; }

        public string? GatheredAnswer { get; private set; } = "before";

        private string _value = "carried";

        protected override async Task OnInitializedAsync()
        {
            if (Read is not null)
            {
                Answer = await StartReadAsync(Read);
                _value = Answer.Value ?? _value;
            }

            if (Gathered is not null)
            {
                GatheredAnswer = await StartReadOrNullAsync(Gathered);
            }
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "p");
            builder.AddAttribute(1, "id", "value");
            builder.AddContent(2, _value);
            builder.CloseElement();
            builder.OpenElement(3, "p");
            builder.AddAttribute(4, "id", "message");
            builder.AddContent(5, Message);
            builder.CloseElement();
            builder.OpenElement(6, "button");
            builder.AddAttribute(7, "id", "act");
            builder.AddAttribute(8, "onclick", EventCallback.Factory.Create(this, () => RunAsync(() => throw new TaskCanceledException("timeout", new TimeoutException()))));
            builder.CloseElement();
        }
    }
}
