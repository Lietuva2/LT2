using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Mps;
using Lt2.Web.Client;
using Lt2.Web.Client.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.16.5 (owner, 2026-11-21): "Projektai, dėl kurių į jus kreipiamasi" has no visible heading on its list's sheet, so
/// the page's title is its sticky head; the way back above it and the lead scroll away.
/// </summary>
public sealed class MpBillsPageTests : BunitContext
{
    public MpBillsPageTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        Services.AddSingleton(DispatchProxy.Create<IMpResponsesApi, ApiFake>());
        AddAuthorization().SetAuthorized("seimo.narys@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        // As the server prerenders it: the head is there before the list is asked for.
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Static", isInteractive: false));
    }

    [Fact]
    public void The_pages_title_is_its_sticky_head_without_the_lead()
    {
        var page = Render<MpBills>();

        var head = page.Find("#page-head");
        head.ClassList.ShouldContain("page-head");
        head.Children.Select(c => c.TagName).ShouldBe(["H1"]);
        page.FindAll(".crumbs").ShouldBeEmpty("a menu item's own page needs no way back (design 8.21)");
        head.NextElementSibling!.ClassList.ShouldContain("page-head__rest");
        head.NextElementSibling!.QuerySelector(".lead").ShouldNotBeNull();
    }

    /// <summary>Design 8.13.1 (owner, 2026-12-31): as in the summaries, the short title leads and the official one stands small under it.</summary>
    [Fact]
    public void A_bills_official_title_stands_under_its_readable_one_and_alone_without_one()
    {
        var page = With(
            new MpBillResponse("XVP-0412", Official, null, 6800, 6000, 4280, 4000, null, PlainTitle: "Didinamas neapmokestinamųjų pajamų dydis", Waiting: true),
            new MpBillResponse("XVP-0413", Official, null, 20, 10, 10, 5, null, Waiting: true));

        page.WaitForElement("#mp-bill-XVP-0412 a").TextContent.ShouldBe("XVP-0412 · Didinamas neapmokestinamųjų pajamų dydis");
        page.Find("#mp-bill-official-XVP-0412").TextContent.ShouldBe("Oficialus pavadinimas: " + Official);
        page.Find("#mp-bill-XVP-0413 a").TextContent.ShouldBe("XVP-0413 · " + Official);
        page.FindAll("#mp-bill-official-XVP-0413").ShouldBeEmpty();
        page.FindAll("#mp-bills-answered").ShouldBeEmpty("no heading over nothing");
        page.FindAll("#mp-bills h3").Select(h => h.TextContent).ShouldBe(["Laukia atsakymo"]);
    }

    /// <summary>Owner, 2026-12-31: the answered bills stand after the others under their own heading, marked, with a small quiet button.</summary>
    [Fact]
    public void Answered_bills_stand_apart_with_a_mark_and_a_quieter_button()
    {
        var page = With(
            new MpBillResponse("XVP-0412", Official, null, 6800, 6000, 4280, 4000, null, Waiting: true),
            new MpBillResponse("XVP-0413", Official, null, 20, 10, 10, 5, Answer("withdrawn"), Waiting: true),
            new MpBillResponse("XVP-0414", Official, null, 20, 10, 10, 5, Answer("published")),
            new MpBillResponse("XVP-0415", Official, null, 20, 10, 10, 5, Answer("hidden")),
            new MpBillResponse("XVP-0416", Official, null, null, null, null, null, Answer("published"), Open: false));

        page.WaitForElements("#mp-bills h3").Select(h => h.TextContent).ShouldBe(["Laukia atsakymo", "Jūsų atsakymai"]);
        page.FindAll("#mp-bills-list > li").Select(l => l.Id).ShouldBe(["mp-bill-XVP-0412", "mp-bill-XVP-0413"]);
        page.FindAll("#mp-bills-answered > li").Select(l => l.Id).ShouldBe(["mp-bill-XVP-0414", "mp-bill-XVP-0415", "mp-bill-XVP-0416"]);

        (string Text, string? Class) Button(string number) => (page.Find("#mp-bill-answer-" + number).TextContent, page.Find("#mp-bill-answer-" + number).ClassName);
        Button("XVP-0412").ShouldBe(("Atsakyti", "btn"));
        Button("XVP-0413").ShouldBe(("Atsakyti", "btn"));
        Button("XVP-0414").ShouldBe(("Keisti", "btn btn--plain btn--compact"));
        page.FindAll("#mp-bill-answer-XVP-0415, #mp-bill-answer-XVP-0416").ShouldBeEmpty("a hidden answer and a closed bill's are not changed");

        page.Find("#mp-bill-response-XVP-0413").TextContent.ShouldBe("Atsakymas atsiimtas");
        page.Find("#mp-bill-response-XVP-0414").TextContent.Trim().ShouldBe("Atsakyta: balsuos už");
        page.Find("#mp-bill-response-XVP-0414").ClassList.ShouldContain("tag");
    }

    private const string Official = "Gyventojų pajamų mokesčio įstatymo pataisa";

    private static MpResponseResponse Answer(string status) =>
        new(Guid.NewGuid(), status, status == "withdrawn" ? null : "for", status == "published" ? "Atsakymas." : null, DateTimeOffset.UnixEpoch, null, null, null, [], null);

    private IRenderedComponent<MpBills> With(params MpBillResponse[] bills)
    {
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("WebAssembly", isInteractive: true));
        ((ApiFake)(object)Services.GetRequiredService<IMpResponsesApi>()).On(
            nameof(IMpResponsesApi.GetMyBillsAsync),
            ApiResult<MpBillsResponse>.Ok(new MpBillsResponse(new MpLinkResponse("jonas-petraitis", "Jonas", "Petraitis", "mp", true), bills)));
        return Render<MpBills>();
    }
}
