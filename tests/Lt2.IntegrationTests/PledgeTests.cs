using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts.Pledges;
using Lt2.Identity;
using Lt2.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.30: pledges towards a goal. One campaign at a time, opened, edited and closed by an administrator; a member pledges
/// at once, a visitor only with the emailed code; closing emails every pledger and deletes the pledges. No answer carries an
/// address or another person's pledge. The tests share the one campaign, so each starts from none open and ends the same.
/// </summary>
public sealed partial class PledgeTests(DatabaseFixture database) : ApiTest(database)
{
    private static PledgeCampaignRequest Campaign(int goal = 1000, DateOnly? lastDay = null) => new()
    {
        Title = "Serveris metams", Text = "Lėšos serveriui ir pašto siuntimui.", Goal = goal, LastDay = lastDay,
    };

    private Task NoOpenCampaignAsync() =>
        Database.ExecuteAsync("DELETE FROM identity.pledge_request; DELETE FROM identity.pledge; DELETE FROM identity.pledge_campaign WHERE closed_at IS NULL;");

    private static async Task<Guid> OpenAsync(TestBrowser admin, PledgeCampaignRequest request)
    {
        using var opened = await admin.PostAsync(PledgeRoutes.AdminCampaigns, request);
        opened.StatusCode.ShouldBe(HttpStatusCode.Created, await opened.Content.ReadAsStringAsync());
        return (await opened.Content.ReadFromJsonAsync<PledgeCampaignCreatedResponse>())!.Id;
    }

    private Task<string?> CodeAsync(string email) => Database.ScalarAsync<string>(
        "SELECT payload->>'code' FROM notify.outbox WHERE kind = 'email.pledge-code' AND payload->>'to' = @to ORDER BY created_at DESC, id DESC LIMIT 1", ("to", email));

    private Task<long> OutboxAsync(string kind, string email) =>
        Database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE kind = @k AND payload->>'to' = @to", ("k", kind), ("to", email));

    [Fact]
    public async Task A_visitors_pledge_counts_only_after_the_emailed_code_and_no_answer_says_whether_the_address_pledged()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            await OpenAsync(admin.Browser, Campaign());
            using var visitor = NewBrowser();
            var email = TestData.Email("remeja");

            for (var i = 0; i < 2; i++)
            {
                using var asked = await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Amount = 10, Kind = "monthly", Months = 12 });
                asked.StatusCode.ShouldBe(HttpStatusCode.Accepted, await asked.Content.ReadAsStringAsync());
                (await asked.Content.ReadAsStringAsync()).ShouldBeEmpty();
            }

            (await OutboxAsync("email.pledge-code", email)).ShouldBe(1, "a replaced code's email, not sent yet, is taken back (design 6.8)");
            var before = await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (before.Sum, before.Count).ShouldBe((0L, 0), "nothing counts before the code");

            // A wrong code is refused and counts nothing.
            var code = await CodeAsync(email);
            code.ShouldNotBeNull();
            var wrong = code == "000000" ? "111111" : "000000";
            using (var refused = await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = wrong }))
            {
                refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            using (var confirmed = await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = code }))
            {
                confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
                var reference = (await confirmed.Content.ReadFromJsonAsync<PledgeConfirmedResponse>())!.Reference;
                reference.ShouldNotBeNull();
                reference.ShouldMatch("^LT2-[A-HJKMNP-Z2-9]{4}$");
                (await Database.ScalarAsync<string>("SELECT payload->>'reference' FROM notify.outbox WHERE kind = 'email.pledge-confirmed' AND payload->>'to' = @to", ("to", email)))
                    .ShouldBe(reference, "the confirmation email carries the payment code");
            }

            var after = await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (after.Sum, after.Count, after.Mine).ShouldBe((120L, 1, (MyPledgeResponse?)null), "a monthly pledge counts its amount times its months");
            (after.ReceivedPercent, after.PledgedPercent).ShouldBe((0, 12));
            (await OutboxAsync("email.pledge-confirmed", email)).ShouldBe(1);

            // The code is used once.
            using (var again = await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = code }))
            {
                again.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            // The same answer whether or not the address pledged; withdrawing takes a code too, and names the campaign.
            using (var withdraw = await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Withdraw = true, CampaignId = after.Id }))
            {
                withdraw.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            }

            using (var nobody = await NewBrowser().PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = TestData.Email("niekas"), Withdraw = true, CampaignId = after.Id }))
            {
                nobody.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            }

            using (var withdrawn = await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = (await CodeAsync(email))! }))
            {
                withdrawn.StatusCode.ShouldBe(HttpStatusCode.OK);
                (await withdrawn.Content.ReadFromJsonAsync<PledgeConfirmedResponse>())!.Reference.ShouldBeNull();
            }

            (await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Count.ShouldBe(0);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    [Fact]
    public async Task A_visitors_request_without_the_bot_check_is_refused_and_sends_nothing()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            await OpenAsync(admin.Browser, Campaign());
            using var visitor = NewBrowser();
            var email = TestData.Email("be-patikros");
            using var refused = await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Amount = 10, BotCheck = "" });
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await OutboxAsync("email.pledge-code", email)).ShouldBe(0);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    [Fact]
    public async Task A_member_pledges_at_once_changes_the_pledge_and_withdraws_it()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            await OpenAsync(admin.Browser, Campaign());
            var (member, email) = await Factory.MemberAsync("Remianti Narė");
            using var _m = member;

            using (var pledged = await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 50, Kind = "once" }))
            {
                pledged.StatusCode.ShouldBe(HttpStatusCode.NoContent, await pledged.Content.ReadAsStringAsync());
            }

            var first = await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (first.Sum, first.Count, first.Mine!.Amount, first.Mine.Kind, first.Mine.Months, first.Mine.Paid).ShouldBe((50L, 1, 50, "once", 1, 0));
            var reference = first.Mine.Reference;

            // A second pledge replaces the first: one per address.
            using (var changed = await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 5, Kind = "monthly", Months = 6 }))
            {
                changed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            }

            var second = await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (second.Sum, second.Count, second.Mine!.Amount, second.Mine.Kind, second.Mine.Months).ShouldBe((30L, 1, 5, "monthly", 6));
            second.Mine.Reference.ShouldBe(reference, "a changed pledge keeps its payment code");
            (await OutboxAsync("email.pledge-code", email)).ShouldBe(0, "a member needs no code");
            (await OutboxAsync("email.pledge-confirmed", email)).ShouldBe(2, "a member is told of each pledge, as a visitor is");
            (await Database.ScalarAsync<bool>(
                "SELECT (payload->>'member')::boolean FROM notify.outbox WHERE kind = 'email.pledge-confirmed' AND payload->>'to' = @to ORDER BY created_at DESC, id DESC LIMIT 1",
                ("to", email))).ShouldBeTrue();

            // In the member's export.
            using (var export = JsonDocument.Parse(await member.Client.GetStringAsync(Lt2.Api.Contracts.ApiRoutes.Me.Export)))
            {
                export.RootElement.GetProperty("pledges").GetArrayLength().ShouldBe(1);
            }

            // Another visitor sees the totals, never the member's pledge.
            var other = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (other.Sum, other.Mine).ShouldBe((30L, (MyPledgeResponse?)null));

            using (var withdrawn = await member.PostAsync(PledgeRoutes.Withdraw, new PledgeWithdrawRequest { CampaignId = first.Id }))
            {
                withdrawn.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            }

            var gone = await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (gone.Count, gone.Mine).ShouldBe((0, (MyPledgeResponse?)null));
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    [Fact]
    public async Task Closing_emails_every_pledger_the_outcome_with_the_payment_link_and_deletes_the_pledges()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 100));

            // One campaign at a time.
            using (var second = await admin.Browser.PostAsync(PledgeRoutes.AdminCampaigns, Campaign()))
            {
                second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            }

            // Only administrators.
            var moderator = await ModeratorAsync();
            using (var refused = await moderator.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "not-reached" }))
            {
                refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            }

            var (member, email) = await Factory.MemberAsync("Uždaroma Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 80, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

            // An edit, and the sum received, show on the bar.
            (await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminCampaignOf(id), Campaign(goal: 200)))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await admin.Browser.PostAsync(PledgeRoutes.AdminReceivedOf(id), new PledgeReceivedRequest { Euros = 30, Note = "Pavedimas į sąskaitą" }))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await admin.Browser.PostAsync(PledgeRoutes.AdminReceivedOf(id), new PledgeReceivedRequest { Euros = 20, Note = "Grynieji renginyje" }))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent, "an entry adds to what was received before");
            (await admin.Browser.PostAsync(PledgeRoutes.AdminReceivedOf(id), new PledgeReceivedRequest { Euros = 5, Note = " " }))
                .StatusCode.ShouldBe(HttpStatusCode.BadRequest, "an entry says what it was");
            var entries = (await admin.Browser.GetJsonAsync<List<PledgeCampaignResponse>>(PledgeRoutes.AdminCampaigns)).Single(c => c.Id == id).ReceivedEntries;
            entries.Select(e => (e.Euros, e.Source, e.Note)).ShouldBe([(20, "admin", "Grynieji renginyje"), (30, "admin", "Pavedimas į sąskaitą")]);
            (await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).ReceivedEntries.ShouldBeEmpty("the entries are the administrators' only");
            var open = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (open.Goal, open.Received, open.ReceivedPercent, open.PledgedPercent).ShouldBe((200, (int?)50, 25, 40));

            using (var closed = await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "reached" }))
            {
                closed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await closed.Content.ReadAsStringAsync());
            }

            var payload = await Database.ScalarAsync<string>(
                "SELECT payload::text FROM notify.outbox WHERE kind = 'email.pledge-outcome' AND payload->>'to' = @to", ("to", email));
            payload.ShouldNotBeNull();
            payload.ShouldContain("\"reached\": true");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c AND (email IS NOT NULL OR user_id IS NOT NULL) AND keep_until IS NULL", ("c", id))).ShouldBe(0, "an address is kept only with its last day for reminders");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'pledge.campaign-closed' AND target LIKE @t", ("t", "%" + id + "%"))).ShouldBe(1);

            var last = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (last.State, last.Outcome, last.Sum, last.Count).ShouldBe(("closed", "reached", 80L, 1));
            (await admin.Browser.GetJsonAsync<List<PledgeCampaignResponse>>(PledgeRoutes.AdminCampaigns)).ShouldContain(c => c.Id == id);

            // Closed takes no pledges.
            using (var late = await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 5, Kind = "once" }))
            {
                late.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            }
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>Design 8.30.3: the page works without JavaScript; its forms post back to it.</summary>
    [Fact]
    public async Task The_page_works_without_javascript_a_visitor_pledges_and_confirms_through_its_forms()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            await OpenAsync(admin.Browser, Campaign());
            using var visitor = NewBrowser();
            var email = TestData.Email("formoje");
            var html = await visitor.Client.GetStringAsync(PledgeRoutes.Page);
            html.ShouldContain("Serveris metams");
            var antiforgery = Antiforgery().Match(html).Groups[1].Value;
            antiforgery.ShouldNotBeEmpty();
            Regex.Match(html, "<input[^>]*id=\"pledge-visitor-amount-20\"[^>]*>").Value.ShouldContain("name=\"Visitor.Choice\"", customMessage: "the radio binds to the form's model");

            using (var posted = await visitor.Client.PostAsync(PledgeRoutes.Page, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "pledge-visitor",
                ["__RequestVerificationToken"] = antiforgery,
                ["Visitor.Email"] = email,
                ["Visitor.Choice"] = "20",
                ["Visitor.Kind"] = "monthly",
                ["Visitor.Months"] = "6",
                ["Visitor.BotCheck"] = await visitor.SolveAsync(),
            })))
            {
                var page = await posted.Content.ReadAsStringAsync();
                posted.StatusCode.ShouldBe(HttpStatusCode.OK, page);
                page.ShouldContain("id=\"pledge-code-form\"", customMessage: Regex.Match(page, "<p class=\"field__error\"[^<]*").Value);
                html = page;
            }

            antiforgery = Antiforgery().Match(html).Groups[1].Value;
            using (var confirmed = await visitor.Client.PostAsync(PledgeRoutes.Page, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "pledge-code",
                ["__RequestVerificationToken"] = antiforgery,
                ["Code.Email"] = email,
                ["Code.Code"] = (await CodeAsync(email))!,
            })))
            {
                var page = await confirmed.Content.ReadAsStringAsync();
                confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, page);
                page.ShouldNotContain("id=\"pledge-code-form\"", customMessage: "the confirmed page shows the thanks, not the code's form again");
                page.ShouldContain("id=\"pledge-pay\"");
                Regex.IsMatch(page, ">[^<]*LT2-[A-Z0-9]{4}").ShouldBeFalse("the pledge's code is not shown (owner, 2026-12-06: Paysera only)");
            }

            var campaign = await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (campaign.Sum, campaign.Count).ShouldBe((120L, 1), "the amount, kind and months chosen on the form: 20 € for 6 months");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    [Fact]
    public async Task Milestones_are_listed_by_sum_marked_on_the_bar_and_the_bar_reaches_the_highest()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var request = Campaign(goal: 3000) with
            {
                Milestones = [new() { Amount = 8000, Text = "Antrasis dizaino etapas" }, new() { Amount = 3000, Text = "Paleidžiame svetainę" }],
            };
            var id = await OpenAsync(admin.Browser, request);
            (await admin.Browser.PostAsync(PledgeRoutes.AdminReceivedOf(id), new PledgeReceivedRequest { Euros = 2000, Note = "Pavedimai" }))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);

            var campaign = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            campaign.Milestones.ShouldBe([new PledgeMilestoneResponse(3000, "Paleidžiame svetainę", 37), new PledgeMilestoneResponse(8000, "Antrasis dizaino etapas", 100)]);
            (campaign.GoalPercent, campaign.ReceivedPercent).ShouldBe((37, 25), "the bar stands for 8 000");

            // Two at one sum are refused.
            using (var twice = await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminCampaignOf(id),
                       Campaign(goal: 3000) with { Milestones = [new() { Amount = 5000, Text = "a" }, new() { Amount = 5000, Text = "b" }] }))
            {
                twice.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            // An edit replaces them; none leaves the bar at the goal.
            (await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminCampaignOf(id), Campaign(goal: 3000))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var plain = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (plain.Milestones.Count, plain.GoalPercent, plain.ReceivedPercent).ShouldBe((0, 100, 66));

            (await NewBrowser().Client.GetStringAsync(PledgeRoutes.Page)).ShouldContain("Tikslas");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>Design 8.30.1 and 8.30.3: what the money is needed for, cost by cost, as an administrator wrote it.</summary>
    [Fact]
    public async Task The_estimate_is_listed_from_the_largest_cost_with_its_sums_and_an_edit_replaces_it()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            var bare = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (bare.EstimateTitle, bare.EstimateNote, bare.Costs.Count).ShouldBe((null, null, 0));
            (await NewBrowser().Client.GetStringAsync(PledgeRoutes.Page)).ShouldNotContain("pledge-estimate");

            var request = Campaign() with
            {
                EstimateTitle = " Pirmieji metai ",
                EstimateNote = "Sumos su PVM.",
                Costs =
                [
                    new() { Name = "Serveriai", Note = "Du serveriai", Amount = 40, Kind = "monthly", Months = 12 },
                    new() { Name = "Domenas", Note = " ", Amount = 20, Kind = "once", Months = 7 },
                    new() { Name = "Saugumo patikra", Amount = 4000, Kind = "once" },
                ],
            };
            using (var saved = await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminCampaignOf(id), request))
            {
                saved.StatusCode.ShouldBe(HttpStatusCode.NoContent, await saved.Content.ReadAsStringAsync());
            }

            PledgeCostResponse[] expected =
            [
                new("Saugumo patikra", null, 4000, "once", 1, 4000),
                new("Serveriai", "Du serveriai", 40, "monthly", 12, 480),
                new("Domenas", null, 20, "once", 1, 20),
            ];
            var campaign = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (campaign.EstimateTitle, campaign.EstimateNote).ShouldBe(("Pirmieji metai", "Sumos su PVM."));
            campaign.Costs.ShouldBe(expected);
            campaign.Goal.ShouldBe(1000, "the estimate never changes the goal");

            // The page, closed until opened: the whole, then the one-time and the monthly costs, each part with its own sum.
            var page = WebUtility.HtmlDecode(await NewBrowser().Client.GetStringAsync(PledgeRoutes.Page));
            var estimate = page[page.IndexOf("id=\"pledge-estimate\"", StringComparison.Ordinal)..page.IndexOf("id=\"pledge-form-sheet\"", StringComparison.Ordinal)];
            estimate.ShouldContain("Pirmieji metai: ");
            estimate[..estimate.IndexOf('>', StringComparison.Ordinal)].ShouldNotContain("open");
            var sums = SumPattern().Matches(estimate).Select(m => WhiteSpacePattern().Replace(m.Value, " ")).ToList();
            sums.ShouldBe(["4 500 €", "4 000 €", "20 €", "4 020 €", "480 €", "40 €", "480 €"]);

            // A monthly cost without its months is refused, and nothing changes.
            using (var refused = await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminCampaignOf(id),
                       Campaign() with { Costs = [new() { Name = "Serveriai", Amount = 40, Kind = "monthly" }] }))
            {
                refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            (await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Costs.ShouldBe(expected);

            // An edit replaces it; without any cost the page shows no estimate.
            (await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminCampaignOf(id), Campaign())).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Costs.ShouldBeEmpty();
            (await NewBrowser().Client.GetStringAsync(PledgeRoutes.Page)).ShouldNotContain("pledge-estimate");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>Design 8.30.1 and 8.30.3: a cost may name one of the campaign's milestones; the page then lists them by milestone.</summary>
    [Fact]
    public async Task The_estimate_says_what_each_milestone_pays_for()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var request = Campaign(goal: 500) with
            {
                Milestones = [new() { Amount = 500, Text = "Startas" }, new() { Amount = 1300, Text = "Metai" }, new() { Amount = 2000, Text = "Plėtra" }],
                Costs =
                [
                    new() { Name = "Serveriai", Amount = 100, Kind = "monthly", Months = 5, Milestone = 500 },
                    new() { Name = "Patikra", Amount = 800, Kind = "once", Milestone = 1300 },
                    new() { Name = "Stalas", Amount = 70, Kind = "once" },
                ],
            };
            var id = await OpenAsync(admin.Browser, request);
            (await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Costs.Select(c => (c.Name, c.Milestone))
                .ShouldBe([("Patikra", 1300), ("Serveriai", 500), ("Stalas", (int?)null)]);

            // By milestone, each named by the sums it lies between; one without costs is left out, costs of none come last.
            var page = WhiteSpacePattern().Replace(WebUtility.HtmlDecode(await NewBrowser().Client.GetStringAsync(PledgeRoutes.Page)), " ");
            CaptionPattern().Matches(page).Select(m => m.Groups[1].Value).ShouldBe(["Iki 500 €: Startas", "Nuo 500 iki 1 300 €: Metai", "Kitos išlaidos"]);

            // A milestone the campaign does not have is refused; so is dropping one a cost still names.
            foreach (var wrong in new[]
                     {
                         request with { Costs = [new() { Name = "Patikra", Amount = 800, Kind = "once", Milestone = 900 }] },
                         request with { Milestones = [] },
                     })
            {
                using var refused = await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminCampaignOf(id), wrong);
                refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>Design 8.30.1: an address kept for reminders goes with the daily clean-up once its last day has passed.</summary>
    [Fact]
    public async Task An_address_kept_for_reminders_goes_after_its_last_day()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 50));
            var (member, _) = await Factory.MemberAsync("Pamiršta Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 60, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "reached" })).StatusCode
                .ShouldBe(HttpStatusCode.NoContent);
            await Database.ExecuteAsync("UPDATE identity.pledge SET keep_until = current_date - 1 WHERE campaign_id = @c", ("c", id));

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<IIdentityMaintenance>().PurgeExpiredAsync(CancellationToken.None);
            }

            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c AND user_id IS NULL AND keep_until IS NULL", ("c", id)))
                .ShouldBe(1, "the pledge stays for its payments, without the account");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    private Task<long> PledgesOfAsync(Guid campaign) =>
        Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c", ("c", campaign));

    /// <summary>
    /// Design 8.30.2, 6.2: a member's pledge is the account's. After the account's address changes, the page still shows it, a
    /// new pledge replaces it, and the pledge takes the new address.
    /// </summary>
    [Fact]
    public async Task A_members_pledge_follows_the_account_when_its_address_changes()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            var (member, email) = await Factory.MemberAsync("Persikėlusi Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 50, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

            // The address changed through "Keisti el. pašto adresą": a code to the address in use, then one to the new address.
            var next = TestData.Email("persikelusi");
            (await member.PostAsync(Lt2.Api.Contracts.ApiRoutes.Me.EmailProofCode)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var proof = (await Factory.LatestCodeAsync(email))!;
            using (var asked = await member.PostAsync(Lt2.Api.Contracts.ApiRoutes.Me.EmailChange, new Lt2.Api.Contracts.Me.EmailChangeRequest { Email = next, ProofCode = proof }))
            {
                asked.StatusCode.ShouldBe(HttpStatusCode.Accepted, await asked.Content.ReadAsStringAsync());
            }

            var code = (await Database.ScalarAsync<string>(
                "SELECT payload->>'code' FROM notify.outbox WHERE kind = 'email.email-change-code' AND payload->>'to' = @to ORDER BY created_at DESC, id DESC LIMIT 1", ("to", next)))!;
            using (var confirmed = await member.PostAsync(Lt2.Api.Contracts.ApiRoutes.Me.EmailConfirm, new Lt2.Api.Contracts.Me.EmailConfirmRequest { Code = code }))
            {
                confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
            }

            (await Database.ScalarAsync<string>("SELECT email FROM identity.pledge WHERE campaign_id = @c", ("c", id))).ShouldBe(next, "the pledge follows the address");
            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine.ShouldNotBeNull();
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 70, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await PledgesOfAsync(id)).ShouldBe(1, "one pledge per account");
            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Amount.ShouldBe(70);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.2: a member's pledge is found by the account even where its address is another (it went out of step), and
    /// takes the account's address at the next change; a visitor's pledge with a member's address keeps the account, so the export
    /// and the account's deletion still find it.
    /// </summary>
    [Fact]
    public async Task A_members_pledge_is_found_by_the_account_and_a_visitor_with_its_address_keeps_it_linked()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            var (member, email) = await Factory.MemberAsync("Susieta Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 50, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var userId = await Database.UserIdAsync(email);

            // Out of step: the pledge holds another address than the account's.
            var old = TestData.Email("sena");
            await Database.ExecuteAsync("UPDATE identity.pledge SET email = @e, normalized_email = lower(@e) WHERE campaign_id = @c", ("e", old), ("c", id));
            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Amount.ShouldBe(50);
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 60, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await PledgesOfAsync(id)).ShouldBe(1);
            (await Database.ScalarAsync<string>("SELECT email FROM identity.pledge WHERE campaign_id = @c", ("c", id))).ShouldBe(email, "it takes the account's address again");

            // A visitor's pledge with the member's address changes that pledge and keeps it the account's.
            using var visitor = NewBrowser();
            (await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Amount = 15, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
            using (var confirmed = await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = (await CodeAsync(email))! }))
            {
                confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
            }

            (await Database.ScalarAsync<Guid?>("SELECT user_id FROM identity.pledge WHERE campaign_id = @c", ("c", id))).ShouldBe(userId);
            using (var export = JsonDocument.Parse(await member.Client.GetStringAsync(Lt2.Api.Contracts.ApiRoutes.Me.Export)))
            {
                export.RootElement.GetProperty("pledges").GetArrayLength().ShouldBe(1);
            }

            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Amount.ShouldBe(15);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// A read while an administrator's change replaces the milestones and the costs gets both from before it or both from after: never the
    /// old milestones with costs that name the new ones.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_read_during_a_change_never_mixes_old_milestones_with_new_costs(bool administrators)
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 500) with
            {
                Milestones = [new() { Amount = 500, Text = "Startas" }],
                Costs = [new() { Name = "Serveriai", Amount = 500, Kind = "once", Milestone = 500 }],
            });
            async Task<PledgeCampaignResponse> ReadAsync() => administrators
                ? (await admin.Browser.GetJsonAsync<List<PledgeCampaignResponse>>(PledgeRoutes.AdminCampaigns)).Single(c => c.Id == id)
                : await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);

            // The read has the milestones and waits for the costs.
            await using var held = await Database.HoldAsync("LOCK TABLE identity.pledge_cost IN ACCESS EXCLUSIVE MODE");
            var reading = ReadAsync();
            await Database.WaitingForTableAsync("identity.pledge_cost", reading);
            await held.ExecuteAsync(
                "UPDATE identity.pledge_milestone SET amount = 900 WHERE campaign_id = @id; UPDATE identity.pledge_cost SET amount = 900, milestone = 900 WHERE campaign_id = @id;",
                ("id", id));
            await held.ReleaseAsync();

            var campaign = await reading;
            (campaign.Milestones.Single().Amount, campaign.Costs.Single().Milestone, campaign.Costs.Single().Total).ShouldBe((500, 500, 500L));
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// An administrator's change of the campaign as the service makes it: under the campaign's lock, not yet committed. The
    /// caller runs its SQL in the returned transaction; <see cref="WaitForCampaignLockAsync"/> waits until a request waits for it.
    /// </summary>
    private static async Task<(Npgsql.NpgsqlConnection Connection, Npgsql.NpgsqlTransaction Transaction)> HoldCampaignAsync(string connectionString, Guid campaign)
    {
        var connection = new Npgsql.NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var command = new Npgsql.NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@k, 0))", connection, transaction);
        command.Parameters.AddWithValue("k", "lt2.pledge-campaign:" + campaign.ToString("N"));
        await command.ExecuteNonQueryAsync();
        return (connection, transaction);
    }

    /// <summary>Waits until a request waits for the campaign's lock, or the request is done (it did not wait).</summary>
    private async Task WaitForCampaignLockAsync(Guid campaign, Task request)
    {
        for (var waited = 0; waited < 100 && !request.IsCompleted; waited++)
        {
            var waiting = await Database.ScalarAsync<long>(
                "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND ((classid::bigint << 32) | objid::bigint) = hashtextextended(@k, 0)",
                ("k", "lt2.pledge-campaign:" + campaign.ToString("N")));
            if (waiting > 0)
            {
                return;
            }

            await Task.Delay(100);
        }
    }

    /// <summary>
    /// Design 8.30.1: a pledge and the closing change the campaign one at a time. A member's pledge sent while the campaign is being
    /// closed waits for the closing and is then refused, so no pledge outlives the close, missing from its counts and emails.
    /// </summary>
    [Fact]
    public async Task A_pledge_sent_while_the_campaign_closes_waits_for_it_and_is_refused()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            var (member, _) = await Factory.MemberAsync("Pavėlavusi Narė");
            using var _m = member;

            var (connection, transaction) = await HoldCampaignAsync(Database.AdminConnectionString, id);
            await using (connection)
            await using (transaction)
            {
                var pledge = member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 50, Kind = "once" });
                await WaitForCampaignLockAsync(id, pledge);
#pragma warning disable CA2100 // Fixed SQL of the test.
                await using (var close = new Npgsql.NpgsqlCommand("UPDATE identity.pledge_campaign SET closed_at = now(), outcome = 'reached' WHERE id = @c", connection, transaction))
#pragma warning restore CA2100
                {
                    close.Parameters.AddWithValue("c", id);
                    await close.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
                using var refused = await pledge;
                await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "pledge.not-open");
            }

            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c", ("c", id))).ShouldBe(0);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.1: withdrawing a paid pledge adds what was paid to "Gauta be pažado" under the campaign's lock, as a payment and an
    /// administrator's entry do, so neither change of the sum received overwrites the other.
    /// </summary>
    [Fact]
    public async Task A_withdrawal_and_an_entry_at_the_same_time_both_stay_in_the_sum_received()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            var (member, _) = await Factory.MemberAsync("Atšaukianti Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 50, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await Database.ExecuteAsync("UPDATE identity.pledge SET paid = 30 WHERE campaign_id = @c", ("c", id));

            // An entry as the service makes it: the sum read, then written back, under the campaign's lock.
            var (connection, transaction) = await HoldCampaignAsync(Database.AdminConnectionString, id);
            await using (connection)
            await using (transaction)
            {
                int before;
#pragma warning disable CA2100 // Fixed SQL of the test.
                await using (var read = new Npgsql.NpgsqlCommand("SELECT coalesce(received, 0) FROM identity.pledge_campaign WHERE id = @c", connection, transaction))
                {
                    read.Parameters.AddWithValue("c", id);
                    before = (int)(await read.ExecuteScalarAsync())!;
                }

                var withdraw = member.PostAsync(PledgeRoutes.Withdraw, new PledgeWithdrawRequest { CampaignId = id });
                await WaitForCampaignLockAsync(id, withdraw);
                await using (var write = new Npgsql.NpgsqlCommand("UPDATE identity.pledge_campaign SET received = @r WHERE id = @c", connection, transaction))
#pragma warning restore CA2100
                {
                    write.Parameters.AddWithValue("c", id);
                    write.Parameters.AddWithValue("r", before + 10);
                    await write.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
                using var withdrawn = await withdraw;
                withdrawn.StatusCode.ShouldBe(HttpStatusCode.NoContent, await withdrawn.Content.ReadAsStringAsync());
            }

            (await Database.ScalarAsync<int>("SELECT received FROM identity.pledge_campaign WHERE id = @c", ("c", id))).ShouldBe(40, "the entry's 10 and the withdrawn pledge's 30");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Owner, 2026-12-14 (design 8.30.2): a pledge can be withdrawn until it is paid in full, also after a reached closing; it goes
    /// with its address (no more asks), what was paid against it is added to "Gauta be pažado", and the page offers the step.
    /// </summary>
    [Fact]
    public async Task After_a_reached_closing_a_member_and_a_visitor_withdraw_their_pledges_and_their_addresses_go()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 50));
            var (member, _) = await Factory.MemberAsync("Atšaukianti Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 30, Kind = "monthly", Months = 3 })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var email = TestData.Email("atsaukia");
            using var visitor = NewBrowser();
            (await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Amount = 40, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
            (await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = (await CodeAsync(email))! })).StatusCode.ShouldBe(HttpStatusCode.OK);
            await Database.ExecuteAsync("UPDATE identity.pledge SET paid = 30 WHERE campaign_id = @c AND user_id IS NOT NULL", ("c", id));
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "reached" })).StatusCode
                .ShouldBe(HttpStatusCode.NoContent);

            // The member's page shows the pledge with its withdrawal; a visitor's page offers the step by address.
            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine.ShouldNotBeNull();
            (await member.Client.GetStringAsync(PledgeRoutes.Page)).ShouldContain("id=\"pledge-member-withdraw-form\"");
            (await NewBrowser().Client.GetStringAsync(PledgeRoutes.Page)).ShouldContain("id=\"pledge-visitor-withdraw-form\"");

            using (var withdrawn = await member.PostAsync(PledgeRoutes.Withdraw, new PledgeWithdrawRequest { CampaignId = id }))
            {
                withdrawn.StatusCode.ShouldBe(HttpStatusCode.NoContent, await withdrawn.Content.ReadAsStringAsync());
            }

            (await PledgesOfAsync(id)).ShouldBe(1);
            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine.ShouldBeNull();
            (await Database.ScalarAsync<int>("SELECT received FROM identity.pledge_campaign WHERE id = @c", ("c", id))).ShouldBe(30, "what was paid stays counted");

            using (var asked = await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Withdraw = true, CampaignId = id }))
            {
                asked.StatusCode.ShouldBe(HttpStatusCode.Accepted, await asked.Content.ReadAsStringAsync());
            }

            using (var confirmed = await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = (await CodeAsync(email))! }))
            {
                confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
            }

            (await PledgesOfAsync(id)).ShouldBe(0, "both pledges went, with their addresses, so no ask goes to them");
            var closed = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (closed.Sum, closed.Count).ShouldBe((130L, 2), "the campaign keeps its totals");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.2 (owner, 2026-12-22): a pledge kept after an earlier campaign closed reached can be withdrawn while another
    /// campaign is open. The page offers it, the open campaign's pledge stays, what was paid stays counted on the earlier one, and
    /// a visitor's answer is the same whatever the address pledged.
    /// </summary>
    [Fact]
    public async Task While_another_campaign_is_open_a_member_and_a_visitor_withdraw_a_pledge_of_an_earlier_reached_one()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var earlier = await OpenAsync(admin.Browser, Campaign(goal: 50));
            var (member, _) = await Factory.MemberAsync("Dviejų Kampanijų Narė");
            using var _m = member;
            var email = TestData.Email("dvi-kampanijos");
            using var visitor = NewBrowser();
            async Task PledgeInBothWaysAsync()
            {
                (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 30, Kind = "monthly", Months = 3 })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
                (await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Amount = 40, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
                (await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = (await CodeAsync(email))! })).StatusCode.ShouldBe(HttpStatusCode.OK);
            }

            Task<List<EarlierPledgeResponse>> EarlierAsync(TestBrowser browser) => browser.GetJsonAsync<List<EarlierPledgeResponse>>(PledgeRoutes.Earlier);

            await PledgeInBothWaysAsync();
            await Database.ExecuteAsync("UPDATE identity.pledge SET paid = 30 WHERE campaign_id = @c AND user_id IS NOT NULL", ("c", earlier));
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(earlier), new PledgeCloseRequest { Outcome = "reached" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await EarlierAsync(member)).ShouldBeEmpty("the campaign closed last is the one the page shows");

            var open = await OpenAsync(admin.Browser, Campaign(goal: 500));
            await PledgeInBothWaysAsync();
            (await PledgesOfAsync(open)).ShouldBe(2);

            // Each sees what is theirs: a member the pledge, a visitor only that the campaign still keeps some.
            var own = (await EarlierAsync(member)).ShouldHaveSingleItem();
            (own.CampaignId, own.Mine!.Amount, own.Mine.Paid).ShouldBe((earlier, 30, 30));
            var offered = (await EarlierAsync(visitor)).ShouldHaveSingleItem();
            (offered.CampaignId, offered.Mine).ShouldBe((earlier, null));
            (await member.Client.GetStringAsync(PledgeRoutes.Page)).ShouldContain($"id=\"pledge-earlier-withdraw-{earlier}\"");
            (await NewBrowser().Client.GetStringAsync(PledgeRoutes.Page)).ShouldContain("id=\"pledge-visitor-earlier-form\"");
            var (stranger, _) = await Factory.MemberAsync("Nepažadėjusi Narė");
            using var _s = stranger;
            (await EarlierAsync(stranger)).ShouldBeEmpty();
            (await stranger.Client.GetStringAsync(PledgeRoutes.Page)).ShouldNotContain("pledge-earlier");

            using (var withdrawn = await member.PostAsync(PledgeRoutes.Withdraw, new PledgeWithdrawRequest { CampaignId = earlier }))
            {
                withdrawn.StatusCode.ShouldBe(HttpStatusCode.NoContent, await withdrawn.Content.ReadAsStringAsync());
            }

            (await PledgesOfAsync(earlier)).ShouldBe(1);
            (await EarlierAsync(member)).ShouldBeEmpty();
            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine.ShouldNotBeNull("the open campaign's pledge stays");
            (await Database.ScalarAsync<int>("SELECT received FROM identity.pledge_campaign WHERE id = @c", ("c", earlier))).ShouldBe(30, "what was paid stays counted");

            // The same answer for an address that pledged nothing.
            using (var nobody = await NewBrowser().PostAsync(
                PledgeRoutes.Pledge, new PledgeRequest { Email = TestData.Email("niekas-anksciau"), Withdraw = true, CampaignId = earlier }))
            {
                nobody.StatusCode.ShouldBe(HttpStatusCode.Accepted, await nobody.Content.ReadAsStringAsync());
            }

            using (var asked = await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Withdraw = true, CampaignId = earlier }))
            {
                asked.StatusCode.ShouldBe(HttpStatusCode.Accepted, await asked.Content.ReadAsStringAsync());
            }

            using (var confirmed = await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = (await CodeAsync(email))! }))
            {
                confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
            }

            (await PledgesOfAsync(earlier)).ShouldBe(0);
            (await PledgesOfAsync(open)).ShouldBe(2, "both pledges of the open campaign stay");
            (await EarlierAsync(visitor)).ShouldBeEmpty("nothing is left to withdraw");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.2: a code asked for withdrawing from the open campaign withdraws there also after that campaign closed reached and
    /// another opened; an unreached or unknown campaign offers nothing and refuses.
    /// </summary>
    [Fact]
    public async Task A_withdrawal_stays_with_the_campaign_it_was_asked_for_and_an_unreached_one_refuses()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var first = await OpenAsync(admin.Browser, Campaign(goal: 50));
            var email = TestData.Email("persigalvojo");
            using var visitor = NewBrowser();
            async Task PledgeAsync()
            {
                (await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Amount = 40, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
                (await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = (await CodeAsync(email))! })).StatusCode.ShouldBe(HttpStatusCode.OK);
            }

            await PledgeAsync();
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(first), new PledgeCloseRequest { Outcome = "reached" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Withdraw = true, CampaignId = first })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var code = (await CodeAsync(email))!;
            var second = await OpenAsync(admin.Browser, Campaign(goal: 500));
            (await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = code })).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await PledgesOfAsync(first)).ShouldBe(0);

            await PledgeAsync();
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(second), new PledgeCloseRequest { Outcome = "not-reached" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await OpenAsync(admin.Browser, Campaign(goal: 500));
            (await visitor.GetJsonAsync<List<EarlierPledgeResponse>>(PledgeRoutes.Earlier)).ShouldBeEmpty();
            foreach (var refused in new[] { second, Guid.NewGuid() })
            {
                using var asked = await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Withdraw = true, CampaignId = refused });
                await asked.ShouldBeProblemAsync(HttpStatusCode.Conflict, "pledge.not-open");
            }
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.2: the page's forms name the campaign they were shown with, so one sent after another campaign opened never
    /// reaches that one: a withdrawal withdraws from its own, a pledge is refused.
    /// </summary>
    [Fact]
    public async Task Forms_shown_with_one_campaign_never_reach_another_opened_since()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var first = await OpenAsync(admin.Browser, Campaign(goal: 50));
            var (member, _) = await Factory.MemberAsync("Seno Puslapio Narė");
            using var _m = member;
            var (late, _) = await Factory.MemberAsync("Vėluojanti Narė");
            using var _l = late;
            var email = TestData.Email("senas-puslapis");
            using var visitor = NewBrowser();
            async Task PledgeInBothWaysAsync()
            {
                (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 30, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
                (await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Amount = 40, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
                (await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = (await CodeAsync(email))! })).StatusCode.ShouldBe(HttpStatusCode.OK);
            }

            await PledgeInBothWaysAsync();
            var ofMember = await member.Client.GetStringAsync(PledgeRoutes.Page);
            var ofLate = await late.Client.GetStringAsync(PledgeRoutes.Page);
            var ofVisitor = await visitor.Client.GetStringAsync(PledgeRoutes.Page);
            (await late.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 20, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var ofLatePledged = await late.Client.GetStringAsync(PledgeRoutes.Page);
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(first), new PledgeCloseRequest { Outcome = "reached" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var second = await OpenAsync(admin.Browser, Campaign(goal: 500));
            await PledgeInBothWaysAsync();

            async Task<string> SendAsync(TestBrowser browser, string page, string form, params (string Name, string Value)[] typed)
            {
                var fields = HiddenFields(page, form);
                foreach (var (name, value) in typed)
                {
                    fields[name] = value;
                }

                using var answer = await browser.Client.PostAsync(PledgeRoutes.Page, new FormUrlEncodedContent(fields));
                var html = await answer.Content.ReadAsStringAsync();
                answer.StatusCode.ShouldBe(HttpStatusCode.OK, html);
                return WebUtility.HtmlDecode(html);
            }

            // A member with pledges in both, and one with a pledge only in the first.
            await SendAsync(member, ofMember, "pledge-member-withdraw-form");
            ((await PledgesOfAsync(first)), await PledgesOfAsync(second)).ShouldBe((2, 2));
            var gone = await SendAsync(late, ofLatePledged, "pledge-member-withdraw-form");
            ((await PledgesOfAsync(first)), await PledgesOfAsync(second)).ShouldBe((1, 2));
            gone.ShouldNotContain("id=\"pledge-member-withdraw-form\"");

            // The visitor's code is asked for the first campaign, and its form shows with it.
            var coded = await SendAsync(
                visitor, ofVisitor, "pledge-visitor-withdraw-form", ("VisitorWithdraw.Email", email), ("VisitorWithdraw.BotCheck", await visitor.SolveAsync()));
            await SendAsync(visitor, coded, "pledge-code-form", ("Code.Code", (await CodeAsync(email))!));
            ((await PledgesOfAsync(first)), await PledgesOfAsync(second)).ShouldBe((0, 2));

            // A pledge meant for the first campaign is not made on the second.
            const string NotOpen = "Šiuo metu šiai kampanijai paramos pažadėti negalima.";
            (await SendAsync(late, ofLate, "pledge-member-form", ("Member.Choice", "20"), ("Member.Kind", "once"))).ShouldContain(NotOpen);
            (await SendAsync(
                visitor, ofVisitor, "pledge-visitor-form",
                ("Visitor.Email", TestData.Email("pavelavo")), ("Visitor.Choice", "20"), ("Visitor.Kind", "once"), ("Visitor.BotCheck", await visitor.SolveAsync()))).ShouldContain(NotOpen);
            (await PledgesOfAsync(second)).ShouldBe(2);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.6: a withdrawal names its campaign. One that does not, or names it by a field the API does not know, is
    /// refused, and no campaign's pledge goes, for a member by either address and for a visitor.
    /// </summary>
    [Fact]
    public async Task A_withdrawal_that_names_no_campaign_is_refused_and_withdraws_nothing()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var (member, _) = await Factory.MemberAsync("Neįvardijusi Narė");
            using var _m = member;
            using var visitor = NewBrowser();
            var email = TestData.Email("neivardijo");
            async Task<Guid> PledgedAsync()
            {
                var id = await OpenAsync(admin.Browser, Campaign(goal: 50));
                (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 30, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
                (await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Amount = 40, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
                (await visitor.PostAsync(PledgeRoutes.Confirm, new PledgeConfirmRequest { Email = email, Code = (await CodeAsync(email))! })).StatusCode.ShouldBe(HttpStatusCode.OK);
                return id;
            }

            var earlier = await PledgedAsync();
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(earlier), new PledgeCloseRequest { Outcome = "reached" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var open = await PledgedAsync();
            var requests = await RequestsAsync(email);

            foreach (var (browser, url, body) in new (TestBrowser, string, object)[]
            {
                (member, PledgeRoutes.Pledge, new { withdraw = true, withdrawFrom = earlier }),
                (member, PledgeRoutes.Pledge, new { withdraw = true }),
                (member, PledgeRoutes.Withdraw, new { withdrawFrom = earlier }),
                (visitor, PledgeRoutes.Pledge, new { email, withdraw = true, withdrawFrom = earlier }),
            })
            {
                using var refused = await browser.PostAsync(url, body);
                refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, url);
                (await refused.Content.ReadAsStringAsync()).ShouldContain("campaignId");
            }

            using (var empty = await member.PostAsync(PledgeRoutes.Withdraw))
            {
                empty.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            (await PledgesOfAsync(earlier), await PledgesOfAsync(open)).ShouldBe((2, 2));
            (await RequestsAsync(email)).ShouldBe(requests, "no code was asked for");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    private async Task<long> RequestsAsync(string email) =>
        await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge_request WHERE normalized_email = @e", ("e", email));

    /// <summary>What a form of the page sends by itself: its hidden fields.</summary>
    private static Dictionary<string, string> HiddenFields(string page, string formId)
    {
        var form = Regex.Match(page, $"<form[^>]*id=\"{formId}\".*?</form>", RegexOptions.Singleline).Value;
        form.ShouldNotBeEmpty(formId);
        return Regex.Matches(form, "<input[^>]*type=\"hidden\"[^>]*>")
            .Select(i => (Name: Regex.Match(i.Value, "name=\"([^\"]*)\"").Groups[1].Value, Value: Regex.Match(i.Value, "value=\"([^\"]*)\"").Groups[1].Value))
            .Where(f => f.Name.Length > 0)
            .ToDictionary(f => f.Name, f => WebUtility.HtmlDecode(f.Value));
    }

    /// <summary>Owner, 2026-12-14: while the campaign awaits its outcome a pledge is withdrawn, not made; after an unreached closing there is none.</summary>
    [Fact]
    public async Task A_pledge_is_withdrawn_while_the_campaign_awaits_its_outcome_and_not_after_an_unreached_closing()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 500));
            var (member, _) = await Factory.MemberAsync("Laukianti Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 20, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await Database.ExecuteAsync("UPDATE identity.pledge_campaign SET last_day = current_date - 2 WHERE id = @c", ("c", id));

            (await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).State.ShouldBe("awaiting");
            await (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 25, Kind = "once" }))
                .ShouldBeProblemAsync(HttpStatusCode.Conflict, "pledge.not-open");
            (await member.PostAsync(PledgeRoutes.Withdraw, new PledgeWithdrawRequest { CampaignId = id })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await PledgesOfAsync(id)).ShouldBe(0);

            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 20, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "not-reached" })).StatusCode
                .ShouldBe(HttpStatusCode.NoContent);
            await (await member.PostAsync(PledgeRoutes.Withdraw, new PledgeWithdrawRequest { CampaignId = id })).ShouldBeProblemAsync(HttpStatusCode.Conflict, "pledge.not-open");
            (await NewBrowser().Client.GetStringAsync(PledgeRoutes.Page)).ShouldNotContain("pledge-visitor-withdraw-form");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex Antiforgery();

    [GeneratedRegex(@"\d[\d\s]*€")]
    private static partial Regex SumPattern();

    [GeneratedRegex("<caption>(.*?)</caption>")]
    private static partial Regex CaptionPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpacePattern();
}
