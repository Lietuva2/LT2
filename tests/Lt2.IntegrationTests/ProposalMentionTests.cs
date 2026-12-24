using System.Data.Common;
using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Digests;
using Lt2.Api.Contracts.Parliament;
using Lt2.Appeals.Application;
using Lt2.Appeals.Infrastructure;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.33.7 (owner, 2026-12-23) over HTTP: an argument or a comment may name one proposal to its bill, by the rules of writing
/// it; the text then leads to the proposal and the proposal lists the shown texts that name it; it is no support and no
/// participation; and an argument in a summary says which proposal it is about. Each test invents a bill with seven described
/// proposals and one without a description, and another bill with one.
/// </summary>
public sealed class ProposalMentionTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9861";
    private const string Other = "XVP-9862";
    private const string Title = "Mažesnis tarifas parduodant šeimos verslą";
    private const int Undescribed = 8;
    private const int OfOther = 9;

    private static NamedProposalResponse Named => new(Id(1), Title, new List<string> { "Ona Jonaitienė", "Jonas Petraitis" }, null);

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-4000-8000-00000000970{n}");

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES
                (gen_random_uuid(), @bill, 'Bandomoji pataisa su minimais pasiūlymais'), (gen_random_uuid(), @other, 'Kita bandomoji pataisa');
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT ('00000000-0000-4000-8000-00000000970' || n)::uuid, (SELECT id FROM parliament.bill WHERE number = CASE WHEN n = 9 THEN @other ELSE @bill END),
                   @bill, date '2026-11-01' + n, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/minimas' || n, false, CASE WHEN n = 1 THEN NULL ELSE 'Pavyzdinė asociacija' END
            FROM generate_series(1, 9) AS n;
            INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id)
            VALUES ('00000000-0000-4000-8000-000000009701', 2, 'Jonas Petraitis', NULL), ('00000000-0000-4000-8000-000000009701', 1, 'Ona Jonaitienė', NULL);
            INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at)
            SELECT ('00000000-0000-4000-8000-00000000970' || n)::uuid, CASE WHEN n = 1 THEN @title ELSE 'Bandomasis pasiūlymas ' || n END, 'Kas keistųsi ' || n || '.', 'ai', now(), now()
            FROM generate_series(1, 9) AS n WHERE n <> 8;
            """,
            ("bill", Bill), ("other", Other), ("title", Title));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await CleanAsync();

    private async Task CleanAsync()
    {
        await Database.FreeBillAsync(Bill);
        await Database.FreeBillAsync(Other);
        await Database.DeleteBillsAsync("XVP-986%");
    }

    private static async Task<BillProposalResponse> ProposalAsync(TestBrowser browser, int n, bool whole = false)
    {
        var page = await browser.GetJsonAsync<BillProposalsResponse>(ParliamentRoutes.BillProposalsByNumber(Bill, whole ? null : 50, whole ? Id(n) : null));
        return page.Items.Concat(page.Decided).Single(p => p.Id == Id(n));
    }

    private static async Task<Guid> ReasonOkAsync(TestBrowser author, string text, int? proposal)
    {
        using var written = await author.WriteReasonAsync(Bill, "for", text, proposal is { } n ? [Id(n)] : []);
        written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
        return (await written.ReadAsync<ReasonCreatedResponse>()).Id;
    }

    [Fact]
    public async Task An_argument_and_a_comment_name_a_proposal_and_it_lists_them()
    {
        var (author, _) = await Factory.MemberAsync("Autorė Mininti");
        using var _a = author;
        var (other, _) = await Factory.MemberAsync("Kitas Narys");
        using var _o = other;
        using var visitor = NewBrowser();
        (await ProposalAsync(visitor, 1)).Mentions.ShouldBeNull();

        var reason = await ReasonOkAsync(author, "Vienkartinis verslo pardavimas nėra nuolatinės pajamos.", 1);
        var plain = await ReasonOkAsync(author, "Argumentas apie visą projektą, o ne pasiūlymą.", null);
        var comment = await other.CommentOkAsync("reason", plain, "Šis pasiūlymas kaip tik išspręstų problemą. " + new string('a', 200), Id(1));

        (await visitor.AllReasonsAsync(Bill)).Single(r => r.Id == reason).Proposals.ShouldHaveSingleItem().ShouldBeEquivalentTo(Named);
        (await visitor.AllReasonsAsync(Bill)).Single(r => r.Id == plain).Proposals.ShouldBeEmpty();
        (await visitor.ThreadAsync("reason", plain)).Items.ShouldHaveSingleItem().Proposals.ShouldHaveSingleItem().ShouldBeEquivalentTo(Named);

        var proposal = await ProposalAsync(visitor, 1);
        var mentions = proposal.Mentions.ShouldNotBeNull();
        (mentions.Reasons, mentions.Comments, proposal.Supporters).ShouldBe((1, 1, 0), "naming one is no support");
        mentions.Latest.Select(m => (m.Kind, m.Id, m.Author.Name)).ShouldBe([("comment", comment, "Kitas Narys"), ("argument", reason, "Autorė Mininti")], "the newest first");
        mentions.Latest[0].Excerpt.ShouldBe("Šis pasiūlymas kaip tik išspręstų problemą.…", "its beginning");
        (await ProposalAsync(visitor, 2)).Mentions.ShouldBeNull();

        // On the page, without JavaScript: the line under the texts, and the list under the proposal, leading to each other.
        var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/{Bill}?komentaras={comment:N}"));
        html.ShouldContain($"id=\"reason-about-{reason}\">Apie pasiūlymą: <a href=\"/seimas/{Bill}?pasiulymas={Id(1):N}#proposal-{Id(1)}\">„{Title}“</a> (Ona Jonaitienė ir dar 1)", customMessage: "who made it, beside the title");
        html.ShouldContain($"id=\"comment-{comment:N}-about\">Apie pasiūlymą:");
        html.ShouldNotContain($"id=\"reason-about-{plain}\"");
        html.ShouldNotContain("Paminėti pasiūlymą", Case.Sensitive, "only in an opened writing box");

        // The oldest proposal stands last, beyond the first five: the link to it shows it, with the section opened.
        html.ShouldNotContain($"id=\"proposal-{Id(1)}\"");
        var linked = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/{Bill}?pasiulymas={Id(1):N}"));
        linked.ShouldContain($"class=\"tl-item tl-item--linked\" id=\"proposal-{Id(1)}\"");
        linked.ShouldContain("Aptariama argumentuose (1) ir komentaruose (1)");
        linked.ShouldContain($"href=\"/seimas/{Bill}?komentaras={comment:N}#comment-{comment:N}\"");
        linked.ShouldContain($"href=\"/seimas/{Bill}?argumentas={reason:N}#reason-{reason}\"");
        System.Text.RegularExpressions.Regex.IsMatch(linked, "id=\"proposals-details\"[^>]* open").ShouldBeTrue();
        foreach (var nothing in new[] { Id(OfOther).ToString("N"), "netikras" })
        {
            var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/{Bill}?pasiulymas={nothing}"));
            System.Text.RegularExpressions.Regex.IsMatch(page, "id=\"proposals-details\"[^>]* open").ShouldBeFalse("an address naming none of the bill's opens nothing");
        }
    }

    /// <summary>
    /// A text edited while the lists are being read, before whichever of the reads: the lists are as before the edit or as after it, so
    /// the words of an argument that waits for a moderator are never in them, and a comment stands only under the proposal its words name.
    /// </summary>
    [Fact]
    public async Task A_text_edited_while_the_lists_are_read_is_in_them_as_it_was_or_not_at_all()
    {
        var (author, _) = await Factory.MemberAsync();
        using var _a = author;
        var reason = await ReasonOkAsync(author, "Vieši argumento žodžiai.", 1);
        var comment = await author.CommentOkAsync("reason", reason, "Komentaras apie pirmąjį pasiūlymą.", Id(1));
        await using var scope = Factory.Services.CreateAsyncScope();
        var reads = scope.ServiceProvider.GetRequiredService<AppealReads>();
        var commands = 0;
        for (var before = 1; before <= commands + 1; before++)
        {
            await SetAsync("published", "Vieši argumento žodžiai.", "Komentaras apie pirmąjį pasiūlymą.", 1);
            var contexts = new PausedContexts(Database.AppConnectionString, before, () => SetAsync("pending", "Laukiantys argumento žodžiai.", "Komentaras apie antrąjį pasiūlymą.", 2));

            var lists = await new ProposalMentionReads(contexts, reads).OfAsync([Id(1), Id(2)], 5, TestContext.Current.CancellationToken);

            commands = Math.Max(commands, contexts.Commands);
            var listed = lists.SelectMany(l => l.Value.Latest.Select(m => (l.Key, m.Excerpt))).ToList();
            listed.ShouldNotContain(l => l.Excerpt.StartsWith("Laukiantys", StringComparison.Ordinal), $"edited before read {before}");
            listed.ShouldAllBe(l => !l.Excerpt.StartsWith("Komentaras", StringComparison.Ordinal) || l.Excerpt.Contains(l.Key == Id(1) ? "pirmąjį" : "antrąjį", StringComparison.Ordinal));
            lists.ShouldAllBe(l => l.Value.Latest.Count == l.Value.Reasons + l.Value.Comments, "the numbers are of the same moment");
        }

        commands.ShouldBeGreaterThan(3);

        Task SetAsync(string status, string words, string commentWords, int proposal) => Database.ExecuteAsync(
            "UPDATE appeals.reason SET status = @status, text = @words WHERE id = @r; UPDATE appeals.comment SET text = @comment, proposal_ids = ARRAY[@p] WHERE id = @c",
            ("status", status), ("words", words), ("r", reason), ("comment", commentWords), ("p", Id(proposal)), ("c", comment));
    }

    [Fact]
    public async Task Only_a_described_proposal_to_the_same_bill_may_be_named_and_an_edit_may_change_it()
    {
        var (author, _) = await Factory.MemberAsync();
        using var _a = author;
        using var visitor = NewBrowser();
        foreach (var wrong in new[] { Undescribed, OfOther, 0 })
        {
            await (await author.WriteReasonAsync(Bill, "for", "Argumentas apie netinkamą pasiūlymą.", Id(wrong))).ShouldBeProblemAsync(HttpStatusCode.NotFound, "proposal.not-found");
        }

        var reason = await ReasonOkAsync(author, "Argumentas, kurio pasiūlymas bus pakeistas.", 1);
        await (await author.CommentAsync("reason", reason, "Komentaras apie kito projekto pasiūlymą.", Id(OfOther))).ShouldBeProblemAsync(HttpStatusCode.NotFound, "proposal.not-found");

        Task<HttpResponseMessage> EditAsync(params Guid[] proposals) =>
            author.SendAsync(HttpMethod.Put, AppealRoutes.ReasonOf(reason), new ReasonRequest { Side = "for", Text = "Argumentas, kurio pasiūlymas pakeistas.", ProposalIds = proposals });
        async Task<IEnumerable<Guid>> NamedAsync() => (await visitor.AllReasonsAsync(Bill)).Single(r => r.Id == reason).Proposals.Select(p => p.Id);
        (await EditAsync(Id(OfOther))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await NamedAsync()).ShouldBe([Id(1)], "a refused edit changes nothing");
        (await EditAsync(Id(2))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await NamedAsync()).ShouldBe([Id(2)]);
        (await EditAsync()).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await NamedAsync()).ShouldBeEmpty();

        var comment = await author.CommentOkAsync("reason", reason, "Komentaras apie pasiūlymą.", Id(1));
        using (var edited = await author.SendAsync(HttpMethod.Put, CommentRoutes.OneOf(comment), new CommentRequest { Text = "Komentaras apie kitą pasiūlymą.", ProposalIds = [Id(3)] }))
        {
            edited.StatusCode.ShouldBe(HttpStatusCode.NoContent, await edited.Content.ReadAsStringAsync());
        }

        (await visitor.ThreadAsync("reason", reason)).Items.ShouldHaveSingleItem().Proposals.ShouldHaveSingleItem().Id.ShouldBe(Id(3));
        using var export = JsonDocument.Parse(await author.Client.GetStringAsync(ApiRoutes.Me.Export));
        var mine = export.RootElement.GetProperty("appeals");
        mine.GetProperty("comments").EnumerateArray().ShouldHaveSingleItem().GetProperty("proposals").EnumerateArray().Select(p => p.GetGuid()).ShouldBe([Id(3)]);
        mine.GetProperty("reasons").EnumerateArray().ShouldHaveSingleItem().GetProperty("proposals").GetArrayLength().ShouldBe(0);

        // A proposal already decided may be named: people write about what became of it.
        await Database.ExecuteAsync("UPDATE parliament.bill_proposal SET withdrawn = true WHERE id = @id", ("id", Id(4)));
        await author.CommentOkAsync("reason", reason, "Gaila, kad šis pasiūlymas atsiimtas.", Id(4));
        (await ProposalAsync(visitor, 4)).Mentions!.Comments.ShouldBe(1);
    }

    /// <summary>Owner, 2026-12-23: a text may mention several, up to five, each once and in the order chosen, and stands under each of them.</summary>
    [Fact]
    public async Task A_text_mentions_up_to_five_proposals_and_stands_under_each()
    {
        var (author, _) = await Factory.MemberAsync();
        using var _a = author;
        using var visitor = NewBrowser();
        using var written = await author.WriteReasonAsync(Bill, "for", "Pirmasis pasiūlymas geresnis už antrąjį.", Id(2), Id(1), Id(2));
        written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
        var reason = (await visitor.AllReasonsAsync(Bill)).ShouldHaveSingleItem();
        reason.Proposals.Select(p => p.Id).ShouldBe([Id(2), Id(1)], "each once, in the order chosen");
        var comment = await author.CommentOkAsync("reason", reason.Id, "Visi penki kartu būtų geriausi.", Id(5), Id(4), Id(3), Id(2), Id(1));
        foreach (var n in new[] { 1, 2 })
        {
            (await ProposalAsync(visitor, n)).Mentions.ShouldNotBeNull().Latest.Select(m => m.Id).ShouldBe([comment, reason.Id]);
        }

        (await ProposalAsync(visitor, 5)).Mentions.ShouldNotBeNull().Latest.Select(m => m.Id).ShouldBe([comment]);
        var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/{Bill}"));
        html.ShouldContain($"id=\"reason-about-{reason.Id}\">Apie pasiūlymus: <a href=\"/seimas/{Bill}?pasiulymas={Id(2):N}#proposal-{Id(2)}\">„Bandomasis pasiūlymas 2“</a> (Pavyzdinė asociacija), <a");

        await (await author.CommentAsync("reason", reason.Id, "Šeši būtų per daug vienam komentarui.", Id(1), Id(2), Id(3), Id(4), Id(5), Id(6))).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "validation");
        await (await author.CommentAsync("reason", reason.Id, "Vienas iš jų yra kito projekto.", Id(1), Id(OfOther))).ShouldBeProblemAsync(HttpStatusCode.NotFound, "proposal.not-found");
    }

    /// <summary>What the bill's page does not show is neither counted nor listed; and a text about a proposal no longer shown stays without its line.</summary>
    [Fact]
    public async Task Only_shown_texts_are_listed_and_only_a_shown_proposal_is_named()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (author, _) = await Factory.MemberAsync();
        using var _a = author;
        using var visitor = NewBrowser();
        var reason = await ReasonOkAsync(author, "Argumentas, kurį moderatorius paslėps su komentaru.", 1);
        var other = await ReasonOkAsync(author, "Argumentas, kuris liks matomas visiems.", 1);
        await author.CommentOkAsync("reason", reason, "Komentaras po paslėptu argumentu.", Id(1));
        var comment = await author.CommentOkAsync("reason", other, "Komentaras, kurį moderatorius paslėps.", Id(1));
        async Task<(int, int)?> CountsAsync() => (await ProposalAsync(visitor, 1)).Mentions is { } m ? (m.Reasons, m.Comments) : null;
        (await CountsAsync()).ShouldBe((2, 2));

        var queued = (await moderator.GetJsonAsync<ModerationBillResponse>(AppealRoutes.ModerationBillOf(Bill))).Reasons.Single(r => r.Id == reason);
        queued.Proposals.ShouldHaveSingleItem().ShouldBeEquivalentTo(Named, "a moderator reads what the words are about");
        (await moderator.PostAsync(AppealRoutes.With(AppealRoutes.HideReason, reason), new StatementRequest { Statement = "Bandymas." })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await CountsAsync()).ShouldBe((1, 1), "the hidden argument and the comment under it");
        await moderator.ActOnCommentAsync(CommentRoutes.Hide, comment);
        (await CountsAsync()).ShouldBe((1, 0));
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET status = 'rejected' WHERE bill_number = @b", ("b", Bill));
        (await CountsAsync()).ShouldBeNull("a hidden record");
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET status = 'open' WHERE bill_number = @b", ("b", Bill));

        async Task<string?> TitleAsync() => (await visitor.AllReasonsAsync(Bill)).Single(r => r.Id == other).Proposals.SingleOrDefault()?.Title;
        await Database.ExecuteAsync("UPDATE parliament.proposal_description SET title = 'Pataisytas pavadinimas' WHERE proposal_id = @id", ("id", Id(1)));
        (await TitleAsync()).ShouldBe("Pataisytas pavadinimas", "read as it is now");
        await Database.ExecuteAsync("UPDATE parliament.bill_proposal SET gone_at = now() WHERE id = @id", ("id", Id(1)));
        (await TitleAsync()).ShouldBeNull("the source no longer lists it");
        await Database.ExecuteAsync("UPDATE parliament.bill_proposal SET gone_at = NULL WHERE id = @id; ", ("id", Id(1)));
        await Database.ExecuteAsync("DELETE FROM parliament.proposal_description WHERE proposal_id = @id", ("id", Id(1)));
        (await TitleAsync()).ShouldBeNull("a moderator removed its description");
    }

    [Fact]
    public async Task A_proposal_lists_the_newest_five_and_all_of_them_when_it_is_asked_for()
    {
        var (author, _) = await Factory.MemberAsync();
        using var _a = author;
        using var visitor = NewBrowser();
        var reason = await ReasonOkAsync(author, "Argumentas, po kuriuo daug komentarų.", null);
        var ids = new List<Guid>();
        for (var i = 1; i <= 7; i++)
        {
            ids.Add(await author.CommentOkAsync("reason", reason, $"Komentaras apie pasiūlymą, numeris {i}.", Id(1)));
        }

        ids.Reverse();
        var few = (await ProposalAsync(visitor, 1)).Mentions.ShouldNotBeNull();
        (few.Comments, few.Total).ShouldBe((7, 7));
        few.Latest.Select(m => m.Id).ShouldBe(ids.Take(5));
        (await ProposalAsync(visitor, 1, whole: true)).Mentions!.Latest.Select(m => m.Id).ShouldBe(ids, "asked for by its id, on the page that holds it");
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai/pasiulymai?q=9861")).ShouldNotContain("Aptariama", customMessage: "the three newest there; none of them named");
    }

    /// <summary>Design 8.33.7: the argument chosen for a summary carries the proposal's title, frozen with it.</summary>
    [Fact]
    public async Task An_argument_in_a_summary_says_which_proposal_it_is_about()
    {
        var (moderator, admin) = ((await ModeratorAsync()).Browser, (await AdministratorAsync()).Browser);
        var monday = ReasonsToComeSteps.MondayInWeeks(74); // no other test makes summaries there
        await using var _t = await admin.WithSettingAsync("Digest:ThresholdMinimum", 1);
        await Database.PlanAsync(Bill, monday.AddDays(3));
        try
        {
            var (member, _) = await Factory.MemberAsync();
            using var _m = member;
            await Database.PrepareBillAsync(member, moderator, Bill, "against", threshold: 1);
            await Database.ExecuteAsync("UPDATE appeals.reason SET proposal_ids = ARRAY[@p, @q]::uuid[] WHERE record_id = (SELECT id FROM appeals.bill_record WHERE bill_number = @b)", ("p", Id(1)), ("q", Id(2)), ("b", Bill));

            (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).SelectMany(r => r.Items).ShouldContain(i => i.BillNumber == Bill);
            await Database.ExecuteAsync("UPDATE parliament.proposal_description SET title = 'Vėliau pataisytas' WHERE proposal_id = @id", ("id", Id(1)));

            using var visitor = NewBrowser();
            var item = (await visitor.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(monday))).SelectMany(r => r.Items).Single(i => i.BillNumber == Bill);
            item.Reasons.ShouldHaveSingleItem().Proposals.ShouldBe([new DigestReasonProposalResponse(Title, true), new DigestReasonProposalResponse("Bandomasis pasiūlymas 2", true)]);
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/suvestines/" + monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)))
                .ShouldContain($"Apie pasiūlymą: „{Title}“ (pavadinimą sukūrė DI)");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = @b", ("b", Bill));
        }
    }

    /// <summary>The module's context, with something done just before its <paramref name="before"/>th query.</summary>
    private sealed class PausedContexts(string connection, int before, Func<Task> then) : DbCommandInterceptor, IDbContextFactory<AppealsDb>
    {
        public int Commands { get; private set; }

        public AppealsDb CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<AppealsDb>();
            options.UseLt2Npgsql(connection, "appeals").AddInterceptors(this);
            return new AppealsDb(options.Options);
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (++Commands == before)
            {
                await then();
            }

            return result;
        }
    }
}
