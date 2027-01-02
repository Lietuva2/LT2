using System.Net;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts.Me;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Web.Components.Layout;
using Lt2.Web.Previews;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.22.5: a link to a public page shows a preview where it is shared, from Open Graph and Twitter card meta tags in the
/// served page: the page's title and one or two sentences, its own absolute address from <c>Site:Address</c> (no query, no
/// fragment, no token) and the site's image, served as a PNG. Pages behind sign-in, token pages and a member's page that is not
/// public carry none, and the private ones are never indexed.
/// </summary>
public sealed partial class LinkPreviewTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Site = SiteFactory.Address;

    [GeneratedRegex("<meta (property|name)=\"([^\"]+)\" content=\"([^\"]*)\"")]
    private static partial Regex Meta();

    [GeneratedRegex("<h1[^>]*>([^<]*)</h1>")]
    private static partial Regex Heading();

    [GeneratedRegex("data-share=\"([^\"]*)\" data-share-title=\"([^\"]*)\"")]
    private static partial Regex Share();

    private static Dictionary<string, string> TagsOf(string html)
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in Meta().Matches(html))
        {
            tags.Add(m.Groups[2].Value, WebUtility.HtmlDecode(m.Groups[3].Value));
        }

        return tags;
    }

    private static string[] PreviewKeys(Dictionary<string, string> tags) =>
        [.. tags.Keys.Where(k => k.StartsWith("og:", StringComparison.Ordinal) || k.StartsWith("twitter:", StringComparison.Ordinal) || k == "description").Order(StringComparer.Ordinal)];

    private static async Task<string> PageAsync(TestBrowser browser, string path)
    {
        using var response = await browser.Client.GetAsync(path, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Every tag a preview has, the address the page's own, and the image served as the PNG it says it is.</summary>
    private static async Task<Dictionary<string, string>> PreviewAsync(TestBrowser browser, string path, string address)
    {
        var html = await PageAsync(browser, path);
        var tags = TagsOf(html);
        if (Share().Match(html) is { Success: true } share)
        {
            // Design 8.11.5: "Dalintis" gives what the preview shows, the same address and the same title.
            WebUtility.HtmlDecode(share.Groups[1].Value).ShouldBe(address, path);
            WebUtility.HtmlDecode(share.Groups[2].Value).ShouldBe(tags["og:title"], path);
        }

        PreviewKeys(tags).ShouldBe(
        [
            "description", "og:description", "og:image", "og:image:alt", "og:image:height", "og:image:type", "og:image:width",
            "og:locale", "og:site_name", "og:title", "og:type", "og:url", "twitter:card",
        ], path);
        tags["og:site_name"].ShouldBe("Lietuva 2.0");
        tags["og:locale"].ShouldBe("lt_LT");
        tags["twitter:card"].ShouldBe("summary_large_image");
        tags["og:url"].ShouldBe(Site + address, path);
        tags["og:url"].ShouldNotContain("#");
        tags["og:url"].Contains('?', StringComparison.Ordinal).ShouldBe(address.Contains('?', StringComparison.Ordinal), path);
        tags["og:title"].ShouldNotBeNullOrWhiteSpace();
        tags["og:description"].ShouldNotBeNullOrWhiteSpace();
        tags["og:description"].Length.ShouldBeLessThanOrEqualTo(LinkPreviewText.MaxLength);
        tags["description"].ShouldBe(tags["og:description"]);
        (tags["og:image:width"], tags["og:image:height"], tags["og:image:type"]).ShouldBe(("1200", "630", "image/png"));
        tags["og:image:alt"].ShouldNotBeNullOrWhiteSpace();

        var image = tags["og:image"];
        image.ShouldStartWith(Site + "/img/");
        using var served = await browser.Client.GetAsync(image[Site.Length..], TestContext.Current.CancellationToken);
        served.StatusCode.ShouldBe(HttpStatusCode.OK, image);
        served.Content.Headers.ContentType?.MediaType.ShouldBe("image/png");
        var bytes = await served.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        bytes[..8].ShouldBe(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "a PNG file");
        // Width and height from the PNG's header (IHDR), big-endian.
        (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)))
            .ShouldBe((1200, 630));
        served.Headers.GetValues("Cross-Origin-Resource-Policy").Single().ShouldBe("cross-origin", "other sites show the image");
        return tags;
    }

    [Fact]
    public async Task The_bill_page_an_mp_and_the_front_page_carry_a_preview_with_their_own_address_and_an_image()
    {
        var site = SiteHost;
        using var visitor = site.NewBrowser();

        // A bill: its number and title, never counts; a share link's code after the "#" is never part of it.
        var bill = await PreviewAsync(visitor, "/seimas/XVP-0412?argumentas=00000000-0000-0000-0000-000000000000", "/seimas/XVP-0412");
        var title = WebUtility.HtmlDecode(Heading().Match(await PageAsync(visitor, "/seimas/XVP-0412")).Groups[1].Value).Trim();
        title.ShouldNotBeNullOrWhiteSpace();
        bill["og:title"].ShouldBe("XVP-0412 · " + title);
        bill["og:type"].ShouldBe("article");
        // Owner, 2026-11-27: a bill's image is its own title card (BillPreviewTests).
        bill["og:image"].ShouldMatch($@"^{Regex.Escape(Site)}/img/bills/XVP-0412/[0-9a-f]{{16}}\.png$");

        var mp = await PreviewAsync(visitor, "/p/jonas-petraitis", "/p/jonas-petraitis");
        mp["og:title"].ShouldBe("Jonas Petraitis");
        mp["og:description"].ShouldContain("Seimo narys");
        mp["og:type"].ShouldBe("website");

        var front = await PreviewAsync(visitor, "/", "/");
        // Owner, 2026-11-26: the start page's preview is the slogan, with an image of its own; every other page has the logo's.
        front["og:title"].ShouldBe("Padėkite Seimui jums atstovauti.");
        front["og:description"].ShouldBe("Seimo projektai, balsavimai ir Seimo nariai vienoje vietoje. Pasakykite Seimui, ko prašote, ir pamatykite, ką jis nusprendė.");
        front["og:image"].ShouldStartWith(Site + "/img/link-preview-home");
        front["og:image:alt"].ShouldBe("Lietuva 2.0: padėkite Seimui jums atstovauti.");
        bill["og:image"].ShouldNotStartWith(Site + "/img/link-preview-home");
        mp["og:image"].ShouldStartWith(Site + "/img/link-preview.");

        foreach (var (path, heading) in new[] { ("/darbotvarke", "Seimo darbotvarkė"), ("/projektai", "Svarstomi projektai"), ("/statistika", null), ("/metodika", "Metodika") })
        {
            var tags = await PreviewAsync(visitor, path, path);
            if (heading is not null)
            {
                tags["og:title"].ShouldBe(heading, path);
            }
        }
    }

    /// <summary>
    /// Design 8.13.1, 8.22.5 (owner, 2026-11-26): the bill's preview carries its readable title and description whoever wrote
    /// them, an AI one included, and neither while a report about the description is open.
    /// </summary>
    [Fact]
    public async Task The_bill_preview_uses_the_readable_title_and_description_whatever_their_source_but_not_while_reported()
    {
        const string Bill = AppealSteps.SecondBill;
        const string Readable = "Keičiama vietinių rinkliavų tvarka";
        const string Description = "Projektas keičia vietinių rinkliavų tvarką.";
        await Database.FreeBillAsync(Bill);
        var moderator = (await ModeratorAsync()).Browser;
        var (member, _) = await Factory.MemberAsync(consent: false);
        using var _m = member;
        Guid? recordId = null;
        try
        {
            var site = SiteHost;
            using var visitor = site.NewBrowser();
            var path = "/seimas/" + Bill;
            var official = (await visitor.GetJsonAsync<Lt2.Api.Contracts.Parliament.BillResponse>(Lt2.Api.Contracts.ParliamentRoutes.BillByNumber(Bill))).Title;
            (await PreviewAsync(visitor, path, path))["og:title"].ShouldBe($"{Bill} · {official}", "without a readable title");
            await DescriptionReadAgreesAsync(visitor, Bill, "without a description");

            using (var described = await moderator.SendAsync(HttpMethod.Put, Lt2.Api.Contracts.AppealRoutes.BillDescriptionOf(Bill),
                       new Lt2.Api.Contracts.Appeals.ModeratorDescriptionRequest { Description = Description, Statement = "Bandymas.", PlainTitle = Readable }))
            {
                described.StatusCode.ShouldBe(HttpStatusCode.NoContent, await described.Content.ReadAsStringAsync());
            }

            foreach (var source in new[] { "moderator", "ai-draft", "ai" })
            {
                await Database.ExecuteAsync("UPDATE appeals.bill_record SET description_source = @s WHERE bill_number = @n", ("s", source), ("n", Bill));
                var tags = await PreviewAsync(visitor, path, path);
                tags["og:title"].ShouldBe($"{Bill} · {Readable}", source);
                tags["og:description"].ShouldBe(Description, source);
                await DescriptionReadAgreesAsync(visitor, Bill, source);
            }

            // An open report about the description: the official title and the generic line, though the page itself is unchanged.
            recordId = await moderator.RecordIdAsync(Bill);
            using (var reported = await member.PostAsync(Lt2.Api.Contracts.AppealRoutes.Reports,
                       new Lt2.Api.Contracts.Appeals.ReportRequest { TargetKind = "record", TargetId = recordId.Value, Ground = "inaccurate", Text = "Netikslu." }))
            {
                reported.StatusCode.ShouldBe(HttpStatusCode.NoContent, await reported.Content.ReadAsStringAsync());
            }

            (await visitor.GetJsonAsync<Lt2.Api.Contracts.Appeals.BillRecordResponse>(Lt2.Api.Contracts.AppealRoutes.RecordOf(Bill))).DescriptionReported.ShouldBeTrue();
            await DescriptionReadAgreesAsync(visitor, Bill, "reported");
            var withheld = await PreviewAsync(visitor, path, path);
            withheld["og:title"].ShouldBe($"{Bill} · {official}");
            withheld.Values.ShouldAllBe(v => !v.Contains(Readable, StringComparison.Ordinal) && !v.Contains(Description, StringComparison.Ordinal));
            WebUtility.HtmlDecode(await PageAsync(visitor, path)).ShouldContain($"<h1>{Readable}</h1>");
        }
        finally
        {
            if (recordId is { } id)
            {
                await Database.ExecuteAsync("DELETE FROM appeals.report WHERE target_id = @id", ("id", id));
            }

            await Database.FreeBillAsync(Bill);
        }
    }

    /// <summary>
    /// The link previews' own read (<c>GET /record/description</c>) answers what the whole record says of the description, and
    /// the bill's page names the image the image's address draws from it (no redirect to another version).
    /// </summary>
    private static async Task DescriptionReadAgreesAsync(TestBrowser visitor, string bill, string because)
    {
        var record = await visitor.GetJsonAsync<Lt2.Api.Contracts.Appeals.BillRecordResponse>(Lt2.Api.Contracts.AppealRoutes.RecordOf(bill));
        (await visitor.GetJsonAsync<Lt2.Api.Contracts.Appeals.RecordDescriptionResponse>(Lt2.Api.Contracts.AppealRoutes.DescriptionOf(bill)))
            .ShouldBe(Lt2.Api.Contracts.Appeals.RecordDescriptionResponse.Of(record), because);

        var image = (await PreviewAsync(visitor, "/seimas/" + bill, "/seimas/" + bill))["og:image"][Site.Length..];
        using var served = await visitor.Client.GetAsync(image, TestContext.Current.CancellationToken);
        served.StatusCode.ShouldBe(HttpStatusCode.OK, $"the page and the image read the same description ({because})");
    }

    [Fact]
    public async Task A_public_members_page_has_a_preview_without_what_they_wrote_and_a_retired_or_unknown_one_has_none()
    {
        var site = SiteHost;
        var (member, _, id) = await site.PublicMemberAsync("Peržiūros Narė", about: "Mano pačios tekstas apie save.");
        using var _m = member;
        var address = (await member.GetJsonAsync<MyProfileResponse>(ProfileRoutes.Mine)).Address.ShouldNotBeNull();
        using var visitor = site.NewBrowser();

        var tags = await PreviewAsync(visitor, address, address);
        tags["og:title"].ShouldBe("Peržiūros Narė");
        Share().IsMatch(await PageAsync(visitor, address)).ShouldBeTrue("a public profile can be shared");
        tags.Values.ShouldAllBe(v => !v.Contains("Mano pačios", StringComparison.Ordinal), "\"Apie mane\" is not in the preview");

        (await member.SavedProfileAsync(null, isPublic: false)).ProfileId.ShouldBeNull();
        foreach (var (path, status) in new[] { (address, HttpStatusCode.Gone), ("/nariai/" + ProfileSteps.UnknownProfileId(), HttpStatusCode.NotFound) })
        {
            using var response = await visitor.Client.GetAsync(path, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(status, path);
            var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            html.ShouldContain("<title>", customMessage: "the page was rendered");
            PreviewKeys(TagsOf(html)).ShouldBeEmpty(path);
        }
    }

    [Fact]
    public async Task The_account_screens_and_token_pages_carry_no_preview_and_are_never_indexed()
    {
        var site = SiteHost;
        var (member, _) = await site.MemberAsync("Paskyros Narė");
        using var _m = member;
        using var visitor = site.NewBrowser();

        var pages = new List<(string Where, HttpResponseMessage Response)>
        {
            ("account", await member.Client.GetAsync("/paskyra", TestContext.Current.CancellationToken)),
            ("security", await member.Client.GetAsync("/paskyra/saugumas", TestContext.Current.CancellationToken)),
            ("sign-in", await visitor.Client.GetAsync("/prisijungti", TestContext.Current.CancellationToken)),
            ("take-over", await visitor.Client.GetAsync("/seimo-narys/perimti", TestContext.Current.CancellationToken)),
            ("office", await visitor.Client.GetAsync("/seimo-narys/biuras", TestContext.Current.CancellationToken)),
            ("representative", await member.Client.GetAsync("/organizacijos/kvietimas", TestContext.Current.CancellationToken)),
            ("mp mail", await visitor.Client.GetAsync("/suvestines/nustatymai/" + new string('b', 43), TestContext.Current.CancellationToken)),
            ("stop link", await visitor.Client.GetAsync("/laiskai/nebegauti/" + new string('c', 43), TestContext.Current.CancellationToken)),
        };

        try
        {
            foreach (var (where, response) in pages)
            {
                response.Content.Headers.ContentType?.MediaType.ShouldBe("text/html", where);
                var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                html.ShouldContain("<title>", customMessage: $"{where}: the page was rendered");
                PreviewKeys(TagsOf(html)).ShouldBeEmpty(where);
                response.Headers.GetValues("X-Robots-Tag").Single().ShouldStartWith("noindex", customMessage: where);
            }

            // The check can fail: a public page read the same way has both.
            using var methodology = await visitor.Client.GetAsync("/metodika", TestContext.Current.CancellationToken);
            PreviewKeys(TagsOf(await methodology.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))).ShouldContain("og:title");
            methodology.Headers.Contains("X-Robots-Tag").ShouldBeFalse();
        }
        finally
        {
            foreach (var (_, response) in pages)
            {
                response.Dispose();
            }
        }
    }

    /// <summary>
    /// Design 8.11.5, 8.22.5 (owner, 2027-01-02): a list of bills or votes is shared as it is filtered, so its preview names the address
    /// with its filters, in the page's own words (an unknown value or how far the list was grown is not in it), and its title says what
    /// was chosen. <c>PreviewAsync</c> checks that "Dalintis" shares the same.
    /// </summary>
    [Fact]
    public async Task A_list_is_shared_as_it_is_filtered_and_its_preview_says_what_was_chosen()
    {
        const string Budget = "biudzeto-ir-finansu-komitetas";
        var site = SiteHost;
        using var visitor = site.NewBrowser();
        foreach (var (path, address, title) in new[]
        {
            ("/projektai?q=XVP-0412&aktualus=visi&rodyti=70&nuo=0&kita=1", "/projektai?q=XVP-0412", "Svarstomi projektai · „XVP-0412“"),
            ("/projektai?q=%23XVP-0412", "/projektai?q=%23XVP-0412", "Svarstomi projektai"),
            ("/projektai?q=Visai+ne+apie+tai", "/projektai?q=Visai%20ne%20apie%20tai", "Svarstomi projektai"),
            ($"/projektai?komitetas={Budget}&planuojami=taip&rikiuoti=data", $"/projektai?rikiuoti=data&planuojami=taip&komitetas={Budget}", "Svarstomi projektai · Biudžeto ir finansų komitetas, planuojami per 14 dienų"),
            ("/projektai?komitetas=nera-tokio&mano=taip", "/projektai", "Svarstomi projektai"),
            ("/projektai/uzdaryti?rikiuoti=aktyvumas", "/projektai/uzdaryti?rikiuoti=aktyvumas", "Baigti svarstyti projektai"),
            ($"/projektai/pasiulymai?komitetas={Budget}", $"/projektai/pasiulymai?komitetas={Budget}", "Pasiūlymai projektams · Biudžeto ir finansų komitetas"),
            ("/darbotvarke?rikiuoti=seimo&komitetas=nera-tokio", "/darbotvarke?rikiuoti=seimo", "Seimo darbotvarkė"),
            ($"/seimas/balsavimai?kas=priemimai&iki=2026-12-01&komitetas={Budget}&rodyti=80", $"/seimas/balsavimai?kas=priemimai&iki=2026-12-01&komitetas={Budget}", "Seimo balsavimai · dėl priėmimo, Biudžeto ir finansų komitetas, iki 2026-12-01"),
            ("/seimas/balsavimai?kas=visi", "/seimas/balsavimai?kas=visi", "Seimo balsavimai"),
            ("/p/jonas-petraitis/balsavimai?balsas=pries&aktualus=taip", "/p/jonas-petraitis/balsavimai?balsas=pries", "Jonas Petraitis: balsavimai · „Prieš“"),
        })
        {
            var tags = await PreviewAsync(visitor, path, address);
            (tags["og:title"], tags["og:image:alt"]).ShouldBe((title, "Lietuva 2.0: " + title), path);
            tags["og:image"].ShouldStartWith(Site + "/img/lists/", Case.Sensitive, path);
            Share().IsMatch(await PageAsync(visitor, path)).ShouldBeTrue(path);
        }

        // "Mano" is the reader's own list: nothing to share, and the preview is the whole list's.
        using var member = site.NewBrowser();
        await member.RegisterAndSignInAsync();
        foreach (var path in new[] { "/projektai", "/projektai/uzdaryti", "/projektai/pasiulymai", "/darbotvarke", "/seimas/balsavimai", "/p/jonas-petraitis/balsavimai" })
        {
            Share().IsMatch(await PageAsync(member, path + "?mano=taip")).ShouldBeFalse(path);
            TagsOf(await PageAsync(member, path + "?mano=taip"))["og:url"].ShouldBe(Site + path);
            Share().IsMatch(await PageAsync(member, path)).ShouldBeTrue(path);
        }
    }

    /// <summary>
    /// A list's picture is drawn from the words in its address, which are signed: the same list has the same picture, kept, and an
    /// address anyone else wrote leads to the site's own image (design 8.22.5).
    /// </summary>
    [Fact]
    public async Task A_lists_picture_is_drawn_only_from_an_address_the_site_wrote()
    {
        var site = SiteHost;
        using var visitor = site.NewBrowser();
        async Task<string> ImageAsync(string path) => TagsOf(await PageAsync(visitor, path))["og:image"][Site.Length..];
        async Task<HttpResponseMessage> GetAsync(string path) => await visitor.Client.GetAsync(path, TestContext.Current.CancellationToken);

        var image = await ImageAsync("/projektai?q=XVP-0412");
        (await ImageAsync("/projektai?q=XVP-0412&rodyti=70")).ShouldBe(image);
        var other = await ImageAsync("/projektai/uzdaryti");
        other.ShouldNotBe(image);
        using var served = await GetAsync(image);
        served.Headers.CacheControl?.ToString().ShouldBe("public, max-age=31536000, immutable");
        using var second = await GetAsync(other);
        (await second.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken))
            .ShouldNotBe(await served.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken), "each list has its own");

        var (words, signature) = (other.Split('/')[3], image.Split('/')[4]);
        foreach (var forged in new[] { $"/img/lists/{words}/{signature}", $"/img/lists/{words}/x.png", "/img/lists/%F0%9F%98%80/0.png", $"/img/lists/{new string('A', 5000)}/{signature}" })
        {
            using var refused = await GetAsync(forged);
            refused.StatusCode.ShouldBe(HttpStatusCode.Redirect, forged);
            refused.Headers.Location?.ToString().ShouldBe("/" + LinkPreviewText.Image);
        }
    }

    [Fact]
    public void A_lists_card_has_the_first_choice_as_its_title_and_the_list_itself_when_nothing_is_chosen()
    {
        ListCard.Of(ListPreview.Of("/projektai", "Svarstomi projektai", "Kvietimas", "#šeima", null, "aktualūs daugeliui", "Biudžeto ir finansų komitetas"))
            .ShouldBe(new ListCard("Svarstomi projektai", "#šeima", "aktualūs daugeliui · Biudžeto ir finansų komitetas", "Kvietimas"));
        ListCard.Of(ListPreview.Of("/projektai", "Svarstomi projektai", null, "aktualūs daugeliui")).ShouldBe(new ListCard("Svarstomi projektai", "Aktualūs daugeliui", null, null));
        ListCard.Of(ListPreview.Of("/projektai", "Svarstomi projektai", "Kvietimas")).ShouldBe(new ListCard(null, "Svarstomi projektai", null, "Kvietimas"));
    }

    /// <summary>A preview carries the site's name, so a link with anyone's words in it says only what bills here hold, and no more words than are looked for.</summary>
    [Theory]
    [InlineData("#šeima", 3, "#šeima")]
    [InlineData(" #šeima   #vaikai ", 3, "#šeima #vaikai")]
    [InlineData("#šeima mokesčiai", 3, "„#šeima mokesčiai“")]
    [InlineData("#", 3, "„#“")]
    [InlineData("Seimas paleistas", 0, null)]
    [InlineData("į į į į į į į į Seimas paleistas", 3, null)]
    [InlineData("  ", 3, null)]
    [InlineData(null, 3, null)]
    public void A_lists_title_names_a_search_only_when_it_found_something(string? query, int found, string? expected) =>
        ListPreview.Search(query, found).ShouldBe(expected);

    [Theory]
    [InlineData("Trumpas aprašymas.", "Trumpas aprašymas.")]
    [InlineData("Pirma eilutė\n\n- punktas vienas\n- punktas du", "Pirma eilutė punktas vienas punktas du")]
    public void A_short_text_is_one_line_without_list_markers(string text, string expected) =>
        LinkPreviewText.Excerpt(text).ShouldBe(expected);

    [Fact]
    public void A_long_text_keeps_whole_sentences_and_a_long_sentence_is_cut_at_a_word()
    {
        var sentence = "Projektas keičia gyventojų pajamų mokesčio tarifus ir lengvatas. ";
        var text = string.Concat(Enumerable.Repeat(sentence, 6));
        var excerpt = LinkPreviewText.Excerpt(text);
        excerpt.Length.ShouldBeLessThanOrEqualTo(LinkPreviewText.MaxLength);
        excerpt.ShouldEndWith("lengvatas.");
        excerpt.ShouldStartWith(sentence.Trim());

        var words = string.Join(' ', Enumerable.Repeat("žodis", 60));
        var cut = LinkPreviewText.Excerpt(words);
        cut.Length.ShouldBeLessThanOrEqualTo(LinkPreviewText.MaxLength);
        cut.ShouldEndWith("žodis…");
    }

    [Theory]
    [InlineData("/seimas/XVP-0412?argumentas=1#reason-1", "/seimas/XVP-0412")]
    [InlineData("seimas/XVP-0412#kodas=ABCD-EFGH", "/seimas/XVP-0412")]
    [InlineData("", "/")]
    public void The_pages_address_has_no_query_and_no_fragment(string path, string expected) =>
        LinkPreviewText.PagePath(path).ShouldBe(expected);
}
