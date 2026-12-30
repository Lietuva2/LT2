using Bunit;
using Lt2.Web.Client.Components;

namespace Lt2.UnitTests.Components;

/// <summary>Design 8.13.1: a bill's title in a list row, the readable title as the link, alone, or the official one where there is none.</summary>
public sealed class BillTitleLinkTests : BunitContext
{
    private const string Official = "Gyventojų pajamų mokesčio įstatymo 20 straipsnio pakeitimo įstatymo projektas";

    private IRenderedComponent<BillTitleLink> Render(string? plain, string? id = null, string? cssClass = null) =>
        Render<BillTitleLink>(p =>
        {
            p.Add(c => c.Href, "/seimas/XVP-0412").Add(c => c.Title, Official).Add(c => c.PlainTitle, plain).Add(c => c.Id, id);
            if (cssClass is not null)
            {
                p.Add(c => c.Class, cssClass);
            }
        });

    [Fact]
    public void Without_a_readable_title_the_official_title_is_the_link()
    {
        var link = Render(null);
        var a = link.Find("a");
        a.TextContent.ShouldBe(Official);
        a.GetAttribute("href").ShouldBe("/seimas/XVP-0412");
        a.ClassList.ShouldContain("tl-item__title");
        link.FindAll("*").Count.ShouldBe(1, "the link is all there is");
    }

    [Fact]
    public void With_a_readable_title_it_is_the_link_alone_without_the_official_title()
    {
        var link = Render("Didinamas neapmokestinamųjų pajamų dydis");
        link.Find("a").TextContent.ShouldBe("Didinamas neapmokestinamųjų pajamų dydis");
        link.FindAll("*").Count.ShouldBe(1, "the link is all there is");
        link.Markup.ShouldNotContain(Official);
    }

    [Fact]
    public void The_class_and_the_id_are_the_callers()
    {
        var link = Render("Trumpas pavadinimas", id: "title-XVP-0412", cssClass: "my-agenda__title");
        link.Find("a").GetAttribute("id").ShouldBe("title-XVP-0412");
        link.Find("a").ClassList.ShouldBe(["my-agenda__title"]);
        Render(null).Find("a").HasAttribute("id").ShouldBeFalse();
        Render(null, cssClass: "").Find("a").HasAttribute("class").ShouldBeFalse("an empty class leaves the link plain");
    }

    [Fact]
    public void Both_titles_are_plain_text_encoded_on_output()
    {
        var plain = Render<BillTitleLink>(p => p.Add(c => c.Href, "/x").Add(c => c.Title, "Oficialus").Add(c => c.PlainTitle, "<script>alert(1)</script>"));
        plain.FindAll("script").ShouldBeEmpty();
        plain.Find("a").TextContent.ShouldBe("<script>alert(1)</script>");
        plain.Markup.ShouldContain("&lt;script&gt;");
        var official = Render<BillTitleLink>(p => p.Add(c => c.Href, "/x").Add(c => c.Title, "<b>oficialus</b> & kita"));
        official.FindAll("b").ShouldBeEmpty();
        official.Find("a").TextContent.ShouldBe("<b>oficialus</b> & kita");
    }
}
