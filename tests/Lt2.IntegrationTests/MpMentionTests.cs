using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.36 over HTTP: an argument or a comment may mention MPs, by the rules of writing it; the list to choose from has the bill's
/// initiators first; the text then shows a line leading to each, and <see cref="IMpTags"/> gives an MP's own feed the shown texts.
/// Each test invents a bill two MPs initiated, and one without initiators.
/// </summary>
public sealed class MpMentionTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9871";
    private const string Other = "XVP-9872";

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES
                (gen_random_uuid(), @bill, 'Bandomoji pataisa su minimais Seimo nariais'), (gen_random_uuid(), @other, 'Kita bandomoji pataisa');
            INSERT INTO parliament.bill_initiator (bill_id, position, person_id)
            SELECT b.id, CASE p.seimas_person_id WHEN @first THEN 1 ELSE 2 END, p.id
            FROM parliament.bill b, parliament.person p WHERE b.number = @bill AND p.seimas_person_id IN (@first, @second);
            """,
            ("bill", Bill), ("other", Other), ("first", MpSteps.Uosyte.SeimasPersonId), ("second", MpSteps.Berzinyte.SeimasPersonId));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await CleanAsync();

    private async Task CleanAsync()
    {
        await Database.FreeBillAsync(Bill);
        await Database.FreeBillAsync(Other);
        await Database.DeleteBillsAsync("XVP-987%");
    }

    private async Task<string> SlugAsync(StandInMp mp) => (await Database.SlugAsync(mp))!;

    private static Task<HttpResponseMessage> ReasonAsync(TestBrowser author, string text, params string[] mps) =>
        author.PostAsync(AppealRoutes.ReasonsOf(Bill), new ReasonRequest { Side = "for", Text = text, MpSlugs = mps });

    private static async Task<Guid> ReasonOkAsync(TestBrowser author, string text, params string[] mps)
    {
        using var written = await ReasonAsync(author, text, mps);
        written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
        return (await written.ReadAsync<ReasonCreatedResponse>()).Id;
    }

    private static Task<HttpResponseMessage> CommentAsync(TestBrowser author, Guid reason, string text, params string[] mps) =>
        author.PostAsync(CommentRoutes.ThreadOf("reason", reason), new CommentRequest { Text = text, MpSlugs = mps });

    private static async Task<Guid> CommentOkAsync(TestBrowser author, Guid reason, string text, params string[] mps)
    {
        using var written = await CommentAsync(author, reason, text, mps);
        written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
        return (await written.ReadAsync<CommentCreatedResponse>()).Id;
    }

    private async Task<IReadOnlyList<MpTag>> TagsAsync(StandInMp mp, DateTimeOffset since = default, Guid reader = default)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMpTags>().OfMpAsync(mp.SeimasPersonId, reader, since, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_list_to_choose_from_has_the_bills_initiators_first_and_only_sitting_mps()
    {
        using var visitor = NewBrowser();
        var items = (await visitor.GetJsonAsync<BillMpsResponse>(ParliamentRoutes.BillMpsByNumber(Bill))).Items;
        items.Take(2).Select(m => (m.Slug, m.Initiator)).ShouldBe([(await SlugAsync(MpSteps.Uosyte), true), (await SlugAsync(MpSteps.Berzinyte), true)], "in the order the source names them");
        items.Skip(2).ShouldAllBe(m => !m.Initiator);
        items.Select(m => m.Slug).ShouldBeUnique();
        items.Select(m => m.Slug).ShouldNotContain(await SlugAsync(MpSteps.Alksninis), "his mandate ended");

        var others = (await visitor.GetJsonAsync<BillMpsResponse>(ParliamentRoutes.BillMpsByNumber(Other))).Items;
        others.ShouldAllBe(m => !m.Initiator);
        others.Select(m => m.Slug).ShouldBe(items.Select(m => m.Slug), ignoreOrder: true);
        others.Where(m => items.Skip(2).Any(i => i.Slug == m.Slug)).Select(m => m.Slug).ShouldBe(items.Skip(2).Select(m => m.Slug), "the others stand in one order on every bill");
        (await visitor.Client.GetAsync(ParliamentRoutes.BillMpsByNumber("XVP-9879"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_bills_page_names_who_initiated_it_three_first_and_the_others_a_press_away()
    {
        using var visitor = NewBrowser();
        var (uosyte, berzinyte) = (await SlugAsync(MpSteps.Uosyte), await SlugAsync(MpSteps.Berzinyte));
        var two = Initiators(await visitor.Client.GetStringAsync("/seimas/" + Bill));
        two.ShouldContain($"/p/{uosyte}\"");
        two.ShouldContain($"/p/{berzinyte}\"");
        two.ShouldNotContain("<details");
        (await visitor.Client.GetStringAsync("/seimas/" + Other)).ShouldNotContain("id=\"initiators\"", Case.Sensitive, "not known: nothing is said");

        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill_initiator (bill_id, position, name)
            SELECT b.id, 2 + n, 'Išgalvotas komitetas ' || n FROM parliament.bill b, generate_series(1, 3) n WHERE b.number = @bill
            """, ("bill", Bill));
        await Task.Delay(TimeSpan.FromSeconds(6), TestContext.Current.CancellationToken); // a page's public reads are shared for five seconds (design 9.5)
        var five = Initiators(await visitor.Client.GetStringAsync("/seimas/" + Bill)).Split("<details");
        five.Length.ShouldBe(2);
        five[0].ShouldContain("komitetas 1");
        five[0].ShouldNotContain("komitetas 2");
        five[1].ShouldContain("ir dar 2");
        five[1].ShouldContain("komitetas 3");
    }

    private static string Initiators(string html)
    {
        var from = WebUtility.HtmlDecode(html[html.IndexOf("id=\"initiators\"", StringComparison.Ordinal)..]);
        return from[..from.IndexOf("</div>", StringComparison.Ordinal)];
    }

    [Fact]
    public async Task An_argument_and_a_comment_mention_mps_and_show_a_line_leading_to_each()
    {
        var (author, _) = await Factory.MemberAsync("Autorė Mininti");
        using var _a = author;
        using var visitor = NewBrowser();
        var (uosyte, berzinyte) = (await SlugAsync(MpSteps.Uosyte), await SlugAsync(MpSteps.Berzinyte));

        var reason = await ReasonOkAsync(author, "Laima Uosytė tai siūlė jau pernai.", uosyte, berzinyte, uosyte);
        var plain = await ReasonOkAsync(author, "Argumentas, kuriame niekas neminimas.");
        var comment = await CommentOkAsync(author, plain, "Ką apie tai mano Eglė Beržinytė?", berzinyte);

        var shown = (await visitor.AllReasonsAsync(Bill)).Single(r => r.Id == reason);
        shown.Mps.ShouldBe([new MentionedMpResponse(uosyte, MpSteps.Uosyte.Name), new MentionedMpResponse(berzinyte, MpSteps.Berzinyte.Name)], "each once, in the order chosen");
        (await visitor.AllReasonsAsync(Bill)).Single(r => r.Id == plain).Mps.ShouldBeEmpty();
        (await visitor.ThreadAsync("reason", plain)).Items.ShouldHaveSingleItem().Mps.ShouldHaveSingleItem().Slug.ShouldBe(berzinyte);

        // On the page, without JavaScript.
        var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/{Bill}?komentaras={comment:N}"));
        html.ShouldContain($"id=\"reason-about-{reason}-people\">Paminėta: <a href=\"/seimo-nariai/{uosyte}\">Laima Uosytė</a>, <a href=\"/seimo-nariai/{berzinyte}\">Eglė Beržinytė</a>");
        html.ShouldContain($"id=\"comment-{comment:N}-about-people\">Paminėta: <a href=\"/seimo-nariai/{berzinyte}\">");
        html.ShouldNotContain($"id=\"reason-about-{plain}-people\"");

        // The author's own copy of their data.
        using var export = JsonDocument.Parse(await author.Client.GetStringAsync(ApiRoutes.Me.Export));
        export.RootElement.GetProperty("appeals").GetProperty("comments").EnumerateArray().ShouldHaveSingleItem()
            .GetProperty("mps").EnumerateArray().Select(m => m.GetInt64()).ShouldBe([MpSteps.Berzinyte.SeimasPersonId]);
    }

    [Fact]
    public async Task Up_to_five_sitting_mps_may_be_mentioned_and_an_edit_may_change_them()
    {
        var (author, _) = await Factory.MemberAsync();
        using var _a = author;
        using var visitor = NewBrowser();
        var (uosyte, klevinskas, former) = (await SlugAsync(MpSteps.Uosyte), await SlugAsync(MpSteps.Klevinskas), await SlugAsync(MpSteps.Alksninis));
        foreach (var wrong in new[] { former, "tokio-nario-nera" })
        {
            await (await ReasonAsync(author, "Argumentas su netinkamu paminėjimu.", uosyte, wrong)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "mp-mention.not-found");
        }

        var six = new List<string>();
        foreach (var mp in new[] { MpSteps.Uosyte, MpSteps.Klevinskas, MpSteps.Berzinyte, MpSteps.Liepaitis, MpSteps.Gluosnis, MpSteps.Eglaite })
        {
            six.Add(await SlugAsync(mp));
        }

        await (await ReasonAsync(author, "Šeši vienam argumentui per daug.", [.. six])).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "validation");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.bill_record WHERE bill_number = @b", ("b", Bill))).ShouldBe(0, "nothing refused was kept");

        var reason = await ReasonOkAsync(author, "Argumentas, kuriame minimi penki.", [.. six.Take(5)]);
        Task<HttpResponseMessage> EditAsync(params string[] mps) =>
            author.SendAsync(HttpMethod.Put, AppealRoutes.ReasonOf(reason), new ReasonRequest { Side = "for", Text = "Argumentas, kurio paminėjimai pakeisti.", MpSlugs = mps });
        async Task<IEnumerable<string>> MentionedAsync() => (await visitor.AllReasonsAsync(Bill)).Single(r => r.Id == reason).Mps.Select(m => m.Slug);
        (await MentionedAsync()).ShouldBe(six.Take(5));
        (await EditAsync("tokio-nario-nera")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await MentionedAsync()).ShouldBe(six.Take(5), "a refused edit changes nothing");
        (await EditAsync(klevinskas)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await MentionedAsync()).ShouldBe([klevinskas]);

        // One mentioned while in the Seimas stays through an edit made after the mandate ended; a new mention of them is refused.
        var comment = await CommentOkAsync(author, reason, "Komentaras apie buvusį narį.", uosyte);
        await Database.ExecuteAsync("UPDATE appeals.comment SET mp_ids = ARRAY[@p] WHERE id = @c", ("p", MpSteps.Alksninis.SeimasPersonId), ("c", comment));
        using (var edited = await author.SendAsync(HttpMethod.Put, CommentRoutes.OneOf(comment), new CommentRequest { Text = "Pataisytas komentaras apie buvusį narį.", MpSlugs = [former] }))
        {
            edited.StatusCode.ShouldBe(HttpStatusCode.NoContent, await edited.Content.ReadAsStringAsync());
        }

        (await visitor.ThreadAsync("reason", reason)).Items.ShouldHaveSingleItem().Mps.ShouldBe([new MentionedMpResponse(former, MpSteps.Alksninis.Name)]);
        await (await CommentAsync(author, reason, "Dar vienas apie buvusį narį.", former)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "mp-mention.not-found");
    }

    /// <summary>What the bill's page does not show reaches no MP; the moderators read whom the words are about.</summary>
    [Fact]
    public async Task An_mps_tags_are_the_shown_texts_newest_first()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (author, _) = await Factory.MemberAsync();
        using var _a = author;
        var slug = await SlugAsync(MpSteps.Liepaitis);
        var first = await ReasonOkAsync(author, "Argumentas, kurį moderatorius paslėps su komentaru.", slug);
        var second = await ReasonOkAsync(author, "Argumentas, kuris liks matomas visiems.", slug);
        var under = await CommentOkAsync(author, first, "Komentaras po paslėptu argumentu.", slug);
        var comment = await CommentOkAsync(author, second, "Komentaras, kurį moderatorius paslėps.", slug);

        async Task<IEnumerable<Guid>> IdsAsync() => (await TagsAsync(MpSteps.Liepaitis)).Select(t => t.TextId);
        var tags = await TagsAsync(MpSteps.Liepaitis);
        tags.Select(t => (t.TextId, t.Kind, t.BillNumber)).ShouldBe([(comment, "comment", Bill), (under, "comment", Bill), (second, "argument", Bill), (first, "argument", Bill)]);
        (await TagsAsync(MpSteps.Liepaitis, tags[1].PublishedAt)).Select(t => t.TextId).ShouldBe([comment, under], "from that moment on");
        (await TagsAsync(MpSteps.Gluosnis)).ShouldBeEmpty();

        (await moderator.GetJsonAsync<ModerationBillResponse>(AppealRoutes.ModerationBillOf(Bill))).Reasons.Single(r => r.Id == first)
            .Mps.ShouldBe([new MentionedMpResponse(slug, MpSteps.Liepaitis.Name)]);
        (await moderator.PostAsync(AppealRoutes.With(AppealRoutes.HideReason, first), new StatementRequest { Statement = "Bandymas." })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await IdsAsync()).ShouldBe([comment, second], "the hidden argument and the comment under it");
        await moderator.ActOnCommentAsync(CommentRoutes.Hide, comment);
        (await IdsAsync()).ShouldBe([second]);
        await Database.ExecuteAsync("UPDATE appeals.reason SET status = 'pending' WHERE id = @id", ("id", second));
        (await IdsAsync()).ShouldBeEmpty("it waits for a moderator");
        await Database.ExecuteAsync("UPDATE appeals.reason SET status = 'published' WHERE id = @id", ("id", second));
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET status = 'rejected' WHERE bill_number = @b", ("b", Bill));
        (await IdsAsync()).ShouldBeEmpty("a hidden record");
    }

    [Fact]
    public async Task What_an_mp_writes_in_their_own_name_is_no_tag_of_themselves()
    {
        using var mp = await Factory.MpAccountAsync(MpSteps.Gluosnis);
        try
        {
            await Database.PrepareBillAsync(mp.Browser, (await ModeratorAsync()).Browser, Bill, side: null);
            var response = (await mp.Browser.RespondOkAsync(Bill, "for", "Balsuosiu už.")).Id;
            var eglaite = await SlugAsync(MpSteps.Eglaite);
            using (var written = await mp.Browser.PostAsync(CommentRoutes.ThreadOf("response", response), new CommentRequest { Text = "Patikslinu kartu su Indre.", MpSlugs = [mp.Slug, eglaite] }))
            {
                written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
            }

            (await TagsAsync(MpSteps.Gluosnis)).ShouldBeEmpty();
            (await TagsAsync(MpSteps.Eglaite)).ShouldHaveSingleItem().Kind.ShouldBe("comment");
        }
        finally
        {
            await mp.Browser.DeleteAccountAsync();
        }
    }

    /// <summary>One who later joins the MP's office wrote it in an organisation's name: nobody is told of their own words, whatever name they bear.</summary>
    [Fact]
    public async Task What_the_reader_wrote_in_an_organisations_name_is_no_tag_for_them_alone()
    {
        var (representative, email) = await Factory.MemberAsync("Tomas Atstovas");
        using var _r = representative;
        await Database.PrepareBillAsync(representative, (await ModeratorAsync()).Browser, Bill, side: null);
        var organisation = await representative.RegisterOrganisationAsync(OrganisationSteps.NewName());
        var statement = (await representative.PublishStatementAsync(Bill, organisation.Slug, "for", "Asociacija pritaria pataisai, nes ji mažina naštą šeimoms.")).Id;
        using (var written = await representative.PostAsync(CommentRoutes.ThreadOf("statement", statement), new CommentRequest { Text = "Apie tai kalbėjome su Indre.", MpSlugs = [await SlugAsync(MpSteps.Eglaite)] }))
        {
            written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
        }

        (await representative.ThreadAsync("statement", statement)).Items.ShouldHaveSingleItem().Author.Voice.ShouldBe("organisation");
        (await TagsAsync(MpSteps.Eglaite)).Count.ShouldBe(1);
        (await TagsAsync(MpSteps.Eglaite, reader: await Database.UserIdAsync(email))).ShouldBeEmpty();
    }
}
