using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Organisations;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Web.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// "Tik mano" beyond the bills and the votes (owner, 2026-12-04): the MPs' list, the organisations' list and the agenda keep
/// what the signed-in member follows, as a filter combined with the others; only in the member's own answer, never cached,
/// refused to a visitor, ignored on a visitor's page.
/// </summary>
public sealed class ListMineTests(DatabaseFixture database) : ApiTest(database)
{
    [Fact]
    public async Task Tik_mano_keeps_the_mps_the_member_follows()
    {
        var ct = TestContext.Current.CancellationToken;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowMpAsync(ReasonsToComeSteps.Petraitis);

        using var answer = await member.Client.GetAsync(ParliamentRoutes.Mps + "?mine=true", ct);
        answer.StatusCode.ShouldBe(HttpStatusCode.OK);
        answer.Headers.CacheControl!.NoStore.ShouldBeTrue("the member's own answer is never kept");
        answer.Headers.ETag.ShouldBeNull();
        var mine = await member.GetJsonAsync<MpListResponse>(ParliamentRoutes.Mps + "?mine=true");
        mine.Items.Select(m => m.Slug).ShouldBe([ReasonsToComeSteps.Petraitis]);
        (await member.GetJsonAsync<MpListResponse>(ParliamentRoutes.Mps + "?mine=true&q=niekasneatitinka")).Items.ShouldBeEmpty("with the search, as any filter");

        var (other, _) = await Factory.MemberAsync();
        using var _o = other;
        (await other.GetJsonAsync<MpListResponse>(ParliamentRoutes.Mps + "?mine=true")).Items.ShouldBeEmpty();

        using var visitor = NewBrowser();
        using var refused = await visitor.Client.GetAsync(ParliamentRoutes.Mps + "?mine=true", ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var page = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/seimo-nariai?mano=taip", ct));
        page.ShouldContain("id=\"mps-mine\" name=\"mano\" value=\"taip\" checked");
        page.ShouldContain("id=\"mp-filters-toggle\">Filtrai (1)</summary>");
        page.ShouldContain($"href=\"/p/{ReasonsToComeSteps.Petraitis}\"");
        var another = (await visitor.GetJsonAsync<MpListResponse>(ParliamentRoutes.Mps)).Items.First(m => m.Slug != ReasonsToComeSteps.Petraitis).Slug;
        page.ShouldNotContain($"href=\"/p/{another}\"");
        var theirs = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimo-nariai?mano=taip", ct));
        theirs.ShouldNotContain("id=\"mps-mine\"");
        theirs.ShouldContain($"href=\"/p/{another}\"", customMessage: "a visitor's mano=taip is ignored");
    }

    [Fact]
    public async Task Tik_mano_keeps_the_organisations_the_member_follows()
    {
        var ct = TestContext.Current.CancellationToken;
        var (rep, _) = await Factory.MemberAsync();
        using var _r = rep;
        var name = "Tik mano asociacija " + Guid.NewGuid().ToString("N")[..8];
        var followed = await rep.RegisterOrganisationAsync(name + " sekama");
        var unfollowed = await rep.RegisterOrganisationAsync(name + " kita");
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        (await member.SendAsync(HttpMethod.Put, FollowRoutes.OrganisationOf(followed.Slug))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var answer = await member.Client.GetAsync(OrganisationRoutes.List(null, mine: true), ct);
        answer.StatusCode.ShouldBe(HttpStatusCode.OK);
        answer.Headers.CacheControl!.NoStore.ShouldBeTrue();
        answer.Headers.ETag.ShouldBeNull();
        var mine = await member.GetJsonAsync<OrganisationListResponse>(OrganisationRoutes.List(null, mine: true));
        mine.Items.Select(o => o.Slug).ShouldBe([followed.Slug]);
        mine.Total.ShouldBe(1);

        using var visitor = NewBrowser();
        using var refused = await visitor.Client.GetAsync(OrganisationRoutes.List(null, mine: true), ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var page = WebUtility.HtmlDecode(await member.Client.GetStringAsync($"/organizacijos?mano=taip&q={Uri.EscapeDataString(name)}", ct));
        page.ShouldContain("id=\"organisations-mine\" name=\"mano\" value=\"taip\" checked");
        page.ShouldContain($"href=\"/o/{followed.Slug}\"");
        page.ShouldNotContain($"href=\"/o/{unfollowed.Slug}\"");
        var theirs = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/organizacijos?mano=taip&q={Uri.EscapeDataString(name)}", ct));
        theirs.ShouldNotContain("id=\"organisations-mine\"");
        theirs.ShouldContain($"href=\"/o/{unfollowed.Slug}\"", customMessage: "a visitor's mano=taip is ignored");
    }

    [Fact]
    public async Task Tik_mano_keeps_the_planned_bills_the_member_follows_on_the_agenda()
    {
        var ct = TestContext.Current.CancellationToken;
        using var moderator = await StaffMembers.SharedAsync(Factory, Database, "moderator");
        var (initiator, _) = await Factory.MemberAsync();
        using var _i = initiator;
        await Database.PrepareBillAsync(initiator, moderator.Browser, AppealSteps.ThirdBill, "for");
        await Database.FreeBillAsync(AppealSteps.SecondBill);
        var day = ReasonsToComeSteps.VilniusToday().AddDays(7);
        await Database.PlanAsync(AppealSteps.SecondBill, day, "adoption", position: 1);
        await Database.PlanAsync(AppealSteps.ThirdBill, day, "adoption", position: 2);
        try
        {
            ForgetAgenda();
            var (member, _) = await Factory.MemberAsync();
            using var _m = member;
            await member.FollowBillAsync(AppealSteps.ThirdBill);
            string Row(string number) => $"id=\"agenda-{day:yyyy-MM-dd}-{number}\"";

            var page = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/darbotvarke?mano=taip&rikiuoti=seimo", ct));
            page.ShouldContain("<b aria-current=\"page\" id=\"interest-mine\">Mano <span class=\"num\">1</span></b>");
            page.ShouldContain("<a href=\"/darbotvarke?rikiuoti=seimo\" id=\"interest-all\">Visi <span class=\"num\">");
            page.ShouldContain("<a href=\"/darbotvarke?rikiuoti=seimo\" id=\"to-all\">");
            page.ShouldMatch("<span class=\"num\">1 iš \\d+ projekt(o|ų)</span>", "the day says it holds more");
            page.ShouldContain(Row(AppealSteps.ThirdBill));
            page.ShouldNotContain(Row(AppealSteps.SecondBill));
            page.ShouldContain("<a href=\"/darbotvarke?mano=taip\" id=\"sort-aktyvumas\">", customMessage: "the order's links keep the filter");

            var whole = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/darbotvarke", ct));
            whole.ShouldContain(Row(AppealSteps.SecondBill));
            whole.ShouldContain("<a href=\"/darbotvarke?mano=taip\" id=\"interest-mine\">Mano <span class=\"num\">1</span></a>", customMessage: "its number stays in every part (owner, 2026-12-30)");
            whole.ShouldNotContain("name=\"mano\"", customMessage: "no box");

            using var visitor = NewBrowser();
            var theirs = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/darbotvarke?mano=taip", ct));
            theirs.ShouldNotContain("id=\"interest-mine\"", customMessage: "a visitor has none of their own");
            theirs.ShouldContain("id=\"sort-seimo\"");
            theirs.ShouldContain(Row(AppealSteps.SecondBill), customMessage: "a visitor's mano=taip is ignored");
        }
        finally
        {
            await Database.UnplanAsync(AppealSteps.SecondBill);
            await Database.UnplanAsync(AppealSteps.ThirdBill);
            ForgetAgenda();
        }
    }

    private void ForgetAgenda() => Factory.Services.GetRequiredService<IMemoryCache>().Remove(FrontPageAgenda.CacheKey);
}
