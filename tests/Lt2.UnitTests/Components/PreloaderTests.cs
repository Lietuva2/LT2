using Bunit;
using Lt2.Web.Client;
using Lt2.Web.Client.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>Design 8.16.7: a part that is still being read shows bars in the shape of what is coming, until it comes or fails.</summary>
public sealed class PreloaderTests : BunitContext
{
    public PreloaderTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
    }

    [Fact]
    public void A_screen_reader_hears_that_it_is_loading_and_none_of_the_bars()
    {
        var preloader = Render<Preloader>(p => p.Add(c => c.Rows, 4));

        preloader.Find("[role=status]").TextContent.ShouldBe("Įkeliama…");
        preloader.FindAll(".preloader--list > .preloader__row").Count.ShouldBe(4);
        preloader.FindAll(".preloader__row").ShouldAllBe(row => row.GetAttribute("aria-hidden") == "true");
    }

    [Fact]
    public void The_hall_is_one_shape_whatever_the_rows() =>
        Render<Preloader>(p => p.Add(c => c.Kind, Preloader.Seats)).FindAll(".preloader--seats .preloader__bar").Count.ShouldBe(1);

    [Fact]
    public void A_read_that_failed_leaves_nothing_loading() =>
        Render<Preloader>(p => p.Add(c => c.Stopped, true)).Markup.Trim().ShouldBeEmpty();
}
