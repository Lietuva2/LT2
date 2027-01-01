using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 9.5, the shared reads: what a page reads that is the same for everyone is kept a few seconds and given to a member's
/// page too; it never depends on who asks, a write through the API ends it at once, and what is the caller's own is never in it.
/// </summary>
public sealed partial class SharedReadsTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Bill = AppealSteps.ThirdBill;

    /// <summary>Where <see cref="ReadingFactory"/> answers every shared read, asked as whoever sends the request.</summary>
    private const string Everything = "/bandymas/bendri-skaitymai";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// What the shared reads rest on: every read on <see cref="SharedReads.Methods"/> answers a visitor, a member who took a side,
    /// marked an argument, commented and represents an organisation, and a moderator with the same bytes.
    /// </summary>
    [Fact]
    public async Task Every_shared_read_is_the_same_for_a_visitor_a_member_and_a_moderator()
    {
        await using var factory = new ReadingFactory(Database);
        using var moderator = await StaffMembers.ActiveAsync(factory, Database, "moderator");
        var bill = await factory.PrepareCommentedBillAsync(Database, moderator.Browser, Bill);
        using var _author = bill.ArgumentAuthor;
        using var _representative = bill.Representative;
        var comment = await bill.ArgumentAuthor.CommentOkAsync("reason", bill.ReasonId, "Pavyzdinis komentaras apie argumentą.");
        var (member, _, profileId) = await factory.PublicMemberAsync();
        using var _member = member;
        (await member.TakeSideAsync(Bill, "against")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using (var marked = await member.SendAsync(HttpMethod.Put, AppealRoutes.EndorsementOf(bill.ReasonId)))
        {
            marked.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using (var agreed = await member.AgreeAsync(comment))
        {
            agreed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using var visitor = factory.NewBrowser();
        var vote = (await visitor.GetJsonAsync<JsonElement>(ParliamentRoutes.Votes)).GetProperty("items")[0].GetProperty("summary").GetProperty("vote").GetProperty("id").GetInt64();
        factory.Arguments = new Dictionary<string, object?>
        {
            ["number"] = Bill,
            ["side"] = "against",
            ["reasonId"] = bill.ReasonId,
            ["kind"] = "reason",
            ["targetId"] = bill.ReasonId,
            ["targetIds"] = new[] { bill.ReasonId },
            ["commentId"] = comment,
            ["date"] = new DateOnly(2026, 11, 2),
            ["shown"] = 10,
            ["olderAccounts"] = false,
            ["year"] = null,
            ["IParliamentApi.GetVoteAsync.id"] = vote,
            ["IProfilesApi.GetMemberAsync.id"] = profileId,
            ["IProfilesApi.GetTextsAsync.id"] = profileId,
            ["IParliamentApi.GetMpVotesAsync.kind"] = null,
            ["IParliamentApi.GetVotesAsync.kind"] = null,
            ["IParliamentApi.GetFactionAsync.slug"] = (await visitor.GetJsonAsync<JsonElement>(ParliamentRoutes.Factions))[0].GetProperty("slug").GetString(),
            ["IParliamentApi.GetCommitteeAsync.slug"] = (await visitor.GetJsonAsync<JsonElement>(ParliamentRoutes.Committees))[0].GetProperty("slug").GetString(),
            ["IOrganisationsApi.GetProfileAsync.slug"] = bill.OrganisationSlug,
            ["slug"] = ReasonsToComeSteps.Petraitis,
        };

        var asVisitor = await ReadAllAsync(visitor, signedIn: false);
        asVisitor.Keys.Order(StringComparer.Ordinal).ShouldBe(
            SharedReads.Methods.SelectMany(m => m.Value.Select(name => $"{m.Key.Name}.{name}")).Order(StringComparer.Ordinal), "every shared read is asked");
        string[] mayBeEmpty = ["IDigestsApi.GetDigestAsync"];
        asVisitor.Where(a => !mayBeEmpty.Contains(a.Key) && !a.Value.Contains("\"isSuccess\":true", StringComparison.OrdinalIgnoreCase)).ShouldBeEmpty("each found what it was asked about");

        foreach (var (who, browser) in new[] { ("member", member), ("author", bill.ArgumentAuthor), ("representative", bill.Representative), ("moderator", moderator.Browser) })
        {
            var answers = await ReadAllAsync(browser, signedIn: true);
            foreach (var (read, answer) in asVisitor)
            {
                answers[read].ShouldBe(answer, $"{read} as the {who}");
            }
        }

        await Database.FreeBillAsync(Bill);
    }

    [Fact]
    public async Task A_members_page_takes_the_kept_answer_until_a_write_through_the_api_and_shows_their_own_side_at_once()
    {
        await Database.FreeBillAsync(Bill);
        await using var factory = new KeepingFactory(Database);
        var (first, firstEmail) = await factory.MemberAsync();
        using var _first = first;
        var (second, _) = await factory.MemberAsync();
        using var _second = second;
        (await first.TakeSideAsync(Bill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Score(await first.Client.GetStringAsync("/seimas/" + Bill, Ct)).ShouldBe("1 : 0", "their own side is in the totals at once");

        // The side goes without the API: another member's page still shows what was read, and is their own page all the same.
        await Database.ExecuteAsync("DELETE FROM appeals.position WHERE user_id = @u", ("u", await Database.UserIdAsync(firstEmail)));
        Score(await second.Client.GetStringAsync("/seimas/" + Bill, Ct)).ShouldBe("1 : 0");
        (await second.GetJsonAsync<BillRecordResponse>(AppealRoutes.RecordOf(Bill))).Counts.For.ShouldBe(0, "an API request reads the database");

        (await second.TakeSideAsync(Bill, "against")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Score(await second.Client.GetStringAsync("/seimas/" + Bill, Ct)).ShouldBe("0 : 1");
        Score(await first.Client.GetStringAsync("/seimas/" + Bill, Ct)).ShouldBe("0 : 1", "every member's");
        await Database.FreeBillAsync(Bill);
    }

    /// <summary>Opening a bill's page notes the visit (design 8.11.8), which no page shows anyone else: the visitors' copy stays.</summary>
    [Fact]
    public async Task A_member_opening_a_bill_ends_no_kept_page()
    {
        await using var factory = new KeepingFactory(Database);
        using var visitor = factory.NewBrowser();
        (await visitor.Client.GetAsync("/seimas/" + Bill, Ct)).Dispose();
        var (member, _) = await factory.MemberAsync();
        using var _member = member;
        (await visitor.Client.GetAsync("/seimas/" + Bill, Ct)).Dispose();
        using (var seen = await member.PostAsync(ApiRoutes.Me.BillSeenOf(Bill), new { }))
        {
            seen.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var again = await visitor.Client.GetAsync("/seimas/" + Bill, Ct);
        again.Headers.Age.ShouldNotBeNull();
    }

    /// <summary>The marks come most often: one ends what is kept about its own bill, and every other bill's page stays.</summary>
    [Fact]
    public async Task A_mark_on_an_argument_or_a_comment_ends_its_own_bills_kept_pages_only()
    {
        await using var factory = new KeepingFactory(Database);
        using var moderator = await StaffMembers.ActiveAsync(factory, Database, "moderator");
        var bill = await factory.PrepareCommentedBillAsync(Database, moderator.Browser, Bill);
        using var _author = bill.ArgumentAuthor;
        using var _representative = bill.Representative;
        var comment = await bill.ArgumentAuthor.CommentOkAsync("reason", bill.ReasonId, "Pavyzdinis komentaras apie argumentą.");
        var (member, _) = await factory.MemberAsync();
        using var _member = member;
        using var visitor = factory.NewBrowser();
        foreach (var (method, address, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Put, AppealRoutes.EndorsementOf(bill.ReasonId), null), (HttpMethod.Delete, AppealRoutes.EndorsementOf(bill.ReasonId), null),
            (HttpMethod.Put, CommentRoutes.AgreementOf(comment), new AgreementRequest { NameShown = true }), (HttpMethod.Delete, CommentRoutes.AgreementOf(comment), null),
        })
        {
            foreach (var page in new[] { Bill, AppealSteps.SecondBill })
            {
                (await visitor.Client.GetAsync("/seimas/" + page, Ct)).Dispose();
            }

            using var marked = await member.SendAsync(method, address, body);
            marked.StatusCode.ShouldBe(HttpStatusCode.NoContent, address);

            using var own = await visitor.Client.GetAsync("/seimas/" + Bill, Ct);
            own.Headers.Age.ShouldBeNull($"{method} {address}: the bill's page is rendered again");
            using var other = await visitor.Client.GetAsync("/seimas/" + AppealSteps.SecondBill, Ct);
            other.Headers.Age.ShouldNotBeNull($"{method} {address}: another bill's page stays");
        }

        await Database.FreeBillAsync(Bill);
    }

    [Fact]
    public async Task An_answer_read_while_a_write_ended_it_is_not_kept()
    {
        using var shared = Keeping();
        var place = Place(shared, nameof(IParliamentApi.GetBillAsync), "XVP-0412", default(CancellationToken))!;
        var read = new TaskCompletionSource<ApiResult<string>>();
        var kept = shared.KeepAsync(place, read.Task);
        shared.EndBill("xvp-0412");
        read.SetResult(ApiResult<string>.Ok("before the write"));
        (await kept).Value.ShouldBe("before the write");
        shared.Find(place).ShouldBeNull();

        // The check can fail: with no write meanwhile the same answer is kept, until the next one.
        var later = Place(shared, nameof(IParliamentApi.GetBillAsync), "XVP-0412", default(CancellationToken))!;
        await shared.KeepAsync(later, Task.FromResult(ApiResult<string>.Ok("after")));
        shared.Find(later).ShouldNotBeNull();
        shared.EndBill("XVP-0533");
        shared.Find(later).ShouldNotBeNull("a write about another bill");
        shared.EndAll();
        shared.Find(later).ShouldBeNull();
    }

    [Fact]
    public async Task A_refused_answer_and_the_callers_own_list_are_never_kept()
    {
        using var shared = Keeping();
        var place = Place(shared, nameof(IParliamentApi.GetBillAsync), "XVP-0412", default(CancellationToken))!;
        await shared.KeepAsync(place, Task.FromResult(ApiResult<string>.Fail(new ApiProblem { Status = 404, Title = "Nerasta" })));
        shared.Find(place).ShouldBeNull();

        Place(shared, nameof(IParliamentApi.GetMpsAsync), null, null, null, null, true, default(CancellationToken)).ShouldBeNull("\"Mano\" is the caller's own");
        Place(shared, nameof(IParliamentApi.GetMpsAsync), null, null, null, null, false, default(CancellationToken)).ShouldNotBeNull();
    }

    private static SharedReads Keeping() => new(Options.Create(new SharedReadsOptions { Seconds = 600 }));

    private static SharedReads.Place? Place(SharedReads shared, string method, params object?[] arguments)
    {
        var read = typeof(IParliamentApi).GetMethod(method)!;
        return shared.PlaceOf(read, read.GetParameters(), arguments);
    }

    private static async Task<Dictionary<string, string>> ReadAllAsync(TestBrowser browser, bool signedIn)
    {
        var answers = (await browser.GetJsonAsync<Dictionary<string, JsonElement>>(Everything)).ToDictionary(a => a.Key, a => a.Value.GetRawText());
        answers.Remove("signedIn", out var asked).ShouldBeTrue();
        asked.ShouldBe(signedIn ? "true" : "false", "asked as who sent it");
        return answers;
    }

    private static string Score(string html) =>
        SideCountRegex().Matches(html) is { Count: 2 } sides ? string.Join(" : ", sides.Select(m => m.Groups[1].Value)) : "(none)";

    [GeneratedRegex("id=\"count-(?:for|against)\">([^<]*)<")]
    private static partial Regex SideCountRegex();

    private sealed class KeepingFactory(DatabaseFixture database) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("SharedReads:Seconds", "600");
            builder.UseSetting("VisitorCache:Seconds", "600");
        }
    }

    /// <summary>Answers <see cref="Everything"/>: each shared read through the pages' own clients, as the session that asks; nothing is kept.</summary>
    private sealed class ReadingFactory(DatabaseFixture database) : Lt2Factory(database)
    {
        /// <summary>What to ask with, by parameter name or <c>Client.Method.parameter</c>; a parameter named in neither keeps its default.</summary>
        public Dictionary<string, object?> Arguments { get; set; } = new Dictionary<string, object?>();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new AnswerFilter(this)));
        }

        private async Task AnswerAsync(HttpContext context)
        {
            context.User = (await context.AuthenticateAsync()).Principal ?? new System.Security.Claims.ClaimsPrincipal();
            var answers = new Dictionary<string, object?> { ["signedIn"] = context.User.Identity?.IsAuthenticated == true };
            foreach (var (api, names) in SharedReads.Methods)
            {
                foreach (var method in api.GetMethods().Where(m => names.Contains(m.Name)))
                {
                    var read = $"{api.Name}.{method.Name}";
                    var arguments = method.GetParameters().Select(p =>
                        Arguments.TryGetValue($"{read}.{p.Name}", out var own) ? own
                        : Arguments.TryGetValue(p.Name!, out var common) ? common
                        : p.HasDefaultValue ? p.ParameterType == typeof(CancellationToken) ? CancellationToken.None : p.DefaultValue
                        : throw new InvalidOperationException($"No argument for {read}.{p.Name}")).ToArray();
                    var task = (Task)method.Invoke(context.RequestServices.GetRequiredService(api), arguments)!;
                    await task;
                    answers[read] = task.GetType().GetProperty("Result", BindingFlags.Public | BindingFlags.Instance)!.GetValue(task);
                }
            }

            await context.Response.WriteAsJsonAsync(answers, JsonSerializerOptions.Web, context.RequestAborted);
        }

        private sealed class AnswerFilter(ReadingFactory factory) : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Map(Everything, branch => branch.Run(factory.AnswerAsync));
                next(app);
            };
        }
    }
}
