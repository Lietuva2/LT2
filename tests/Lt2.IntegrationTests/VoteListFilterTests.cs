using System.Net;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.18 (owner, 2026-12-04): the lists of votes (<c>/seimas/balsavimai</c> and an MP's, <c>/p/{slug}/balsavimai</c>) take
/// the bills' main committee and a member's "Tik mano" (votes on the bills they follow) like the bills list: combined with the
/// other filters; "Tik mano" only in the member's own answer, never cached, refused to a visitor, ignored on a visitor's page.
/// The filters beyond the search are in a "Filtrai" disclosure, open once one is set.
/// </summary>
public sealed partial class VoteListFilterTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Slug = "jonas-petraitis";
    private const string Budget = "biudzeto-ir-finansu-komitetas";

    [GeneratedRegex("id=\"mp-votes-shown\"[^>]*>([^<]*)<")]
    private static partial Regex Shown();

    private static string MpVotes(string query) => ParliamentRoutes.MpVotesBySlug(Slug) + "?limit=300" + query;

    [Fact]
    public async Task Tik_mano_keeps_the_votes_on_the_members_followed_bills_only_in_their_own_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        using var visitor = NewBrowser();
        var all = await visitor.GetJsonAsync<MpVotesResponse>(MpVotes(""));
        var number = all.Items.First(v => v.Vote.Bill != null).Vote.Bill!.Number;

        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(number);

        using var answer = await member.Client.GetAsync(MpVotes("&mine=true"), ct);
        answer.StatusCode.ShouldBe(HttpStatusCode.OK);
        answer.Headers.CacheControl!.NoStore.ShouldBeTrue("the member's own answer is never kept");
        answer.Headers.ETag.ShouldBeNull();
        var mine = await member.GetJsonAsync<MpVotesResponse>(MpVotes("&mine=true"));
        mine.Items.ShouldNotBeEmpty();
        mine.Items.ShouldAllBe(v => v.Vote.Bill != null && v.Vote.Bill.Number == number);
        mine.Total.ShouldBe(all.Items.Count(v => v.Vote.Bill != null && v.Vote.Bill.Number == number));

        // With the other filters, as any filter.
        (await member.GetJsonAsync<MpVotesResponse>(MpVotes("&mine=true&q=XVP-0000-niekur"))).Items.ShouldBeEmpty();

        var history = await member.GetJsonAsync<VoteListResponse>(ParliamentRoutes.Votes + "?kind=all&limit=300&mine=true");
        history.Items.ShouldNotBeEmpty();
        history.Items.ShouldAllBe(i => i.Summary.Vote.Bill != null && i.Summary.Vote.Bill.Number == number);

        var (other, _) = await Factory.MemberAsync();
        using var _o = other;
        (await other.GetJsonAsync<MpVotesResponse>(MpVotes("&mine=true"))).Items.ShouldBeEmpty();
        (await other.GetJsonAsync<VoteListResponse>(ParliamentRoutes.Votes + "?mine=true")).Items.ShouldBeEmpty();

        using var refused = await visitor.Client.GetAsync(MpVotes("&mine=true"), ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var refusedHistory = await visitor.Client.GetAsync(ParliamentRoutes.Votes + "?mine=true", ct);
        refusedHistory.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // The pages: "Mano" chosen in the switch, a search staying in it; a visitor has no such choice and gets every vote.
        var page = WebUtility.HtmlDecode(await member.Client.GetStringAsync($"/p/{Slug}/balsavimai?mano=taip", ct));
        page.ShouldContain($"<b aria-current=\"page\" id=\"interest-mine\">Mano <span class=\"num\">{mine.Total}</span></b>");
        page.ShouldContain($"<a href=\"/p/{Slug}/balsavimai?aktualus=visi\" id=\"interest-all\">Visi <span class=\"num\">{all.Total}</span></a>");
        page.ShouldContain("<input type=\"hidden\" name=\"mano\" value=\"taip\"");
        page.ShouldContain("id=\"mp-votes-filters-toggle\">Filtrai</summary>", customMessage: "it is no filter");
        page.ShouldContain("&mano=taip\" id=\"mp-votes-", customMessage: "the ballot's links keep it");
        var searched = WebUtility.HtmlDecode(await member.Client.GetStringAsync($"/p/{Slug}/balsavimai?mano=taip&q=XVP-0000-niekur", ct));
        searched.ShouldContain($"<a href=\"/p/{Slug}/balsavimai?mano=taip\">", customMessage: "clearing the search stays in it");
        var theirs = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/p/{Slug}/balsavimai?mano=taip", ct));
        theirs.ShouldNotContain("id=\"interest-mine\"");
        theirs.ShouldContain("<details class=\"more filters__more\" id=\"mp-votes-filters\">", customMessage: "closed: nothing applies");
        Shown().Match(theirs).Groups[1].Value.ShouldBe(
            Shown().Match(WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/p/{Slug}/balsavimai", ct))).Groups[1].Value, "a visitor's mano=taip is ignored");

        var historyPage = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/seimas/balsavimai?mano=taip", ct));
        historyPage.ShouldContain("<b aria-current=\"page\" id=\"interest-mine\">Mano <span class=\"num\">");

        // Owner, 2026-12-30: its number stays when another part is shown, of what the same search and filters find.
        async Task<string> Page(string path) => WebUtility.HtmlDecode(await member.Client.GetStringAsync(path, ct));
        var ofHistory = (await member.GetJsonAsync<VoteListResponse>(ParliamentRoutes.Votes + "?limit=1&mine=true")).Total;
        (await Page("/seimas/balsavimai?aktualus=visi")).ShouldContain($"id=\"interest-mine\">Mano <span class=\"num\">{ofHistory}</span></a>");
        (await Page($"/p/{Slug}/balsavimai?aktualus=visi")).ShouldContain($"id=\"interest-mine\">Mano <span class=\"num\">{mine.Total}</span></a>");
        (await Page($"/p/{Slug}/balsavimai?aktualus=visi&q=XVP-0000-niekur")).ShouldContain("id=\"interest-mine\">Mano <span class=\"num\">0</span></a>");
        WebUtility.HtmlDecode(await other.Client.GetStringAsync("/seimas/balsavimai?mano=taip", ct)).ShouldContain("Balsavimų dėl jūsų sekamų projektų čia dar nėra.");
    }

    [Fact]
    public async Task The_committee_keeps_the_votes_on_the_bills_it_leads()
    {
        var ct = TestContext.Current.CancellationToken;
        using var visitor = NewBrowser();
        var all = await visitor.GetJsonAsync<MpVotesResponse>(MpVotes(""));
        var number = all.Items.First(v => v.Vote.Bill != null).Vote.Bill!.Number;
        var lead = await Database.ScalarAsync<Guid?>("SELECT lead_committee_id FROM parliament.bill WHERE number = @number", ("number", number));
        try
        {
            await Database.ExecuteAsync(
                "UPDATE parliament.bill SET lead_committee_id = (SELECT id FROM parliament.body WHERE slug = @slug) WHERE number = @number",
                ("slug", Budget), ("number", number));
            var led = await Database.ScalarAsync<long>(
                "SELECT count(*) FROM parliament.bill WHERE lead_committee_id = (SELECT id FROM parliament.body WHERE slug = @slug)", ("slug", Budget));

            var committee = await visitor.GetJsonAsync<MpVotesResponse>(MpVotes("&committee=" + Budget));
            committee.Items.ShouldNotBeEmpty();
            committee.Items.ShouldContain(v => v.Vote.Bill != null && v.Vote.Bill.Number == number);
            if (led == 1)
            {
                committee.Items.ShouldAllBe(v => v.Vote.Bill != null && v.Vote.Bill.Number == number);
            }

            (await visitor.GetJsonAsync<MpVotesResponse>(MpVotes("&committee=nera-tokio"))).Items.ShouldBeEmpty("a committee that leads nothing keeps nothing");
            var history = await visitor.GetJsonAsync<VoteListResponse>(ParliamentRoutes.Votes + "?kind=all&limit=300&committee=" + Budget);
            history.Items.ShouldContain(i => i.Summary.Vote.Bill != null && i.Summary.Vote.Bill.Number == number);

            var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/balsavimai?komitetas={Budget}", ct));
            page.ShouldContain($"<option value=\"{Budget}\" selected");
            page.ShouldContain("id=\"votes-filters-toggle\">Filtrai (1)</summary>");
            var unknown = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/balsavimai?komitetas=nera-tokio", ct));
            unknown.ShouldContain("id=\"votes-filters-toggle\">Filtrai</summary>", customMessage: "a committee the term does not have is none");
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.bill SET lead_committee_id = @lead WHERE number = @number", ("lead", lead is { } l ? l : DBNull.Value), ("number", number));
        }
    }
}
