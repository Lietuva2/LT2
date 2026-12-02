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
    private static PledgeCampaignRequest Campaign(int goal = 1000, DateOnly? lastDay = null, string? transfer = null) => new()
    {
        Title = "Serveris metams", Text = "Lėšos serveriui ir pašto siuntimui.", Goal = goal, LastDay = lastDay, TransferDetails = transfer,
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

            using (var asked = await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Amount = 10, Kind = "monthly", Months = 12 }))
            {
                asked.StatusCode.ShouldBe(HttpStatusCode.Accepted, await asked.Content.ReadAsStringAsync());
                (await asked.Content.ReadAsStringAsync()).ShouldBeEmpty();
            }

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

            // The same answer whether or not the address pledged; withdrawing takes a code too.
            using (var withdraw = await visitor.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = email, Withdraw = true }))
            {
                withdraw.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            }

            using (var nobody = await NewBrowser().PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Email = TestData.Email("niekas"), Withdraw = true }))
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

            using (var withdrawn = await member.PostAsync(PledgeRoutes.Withdraw))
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
    public async Task Closing_emails_every_pledger_the_outcome_with_the_payment_details_and_deletes_the_pledges()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 100, transfer: "VšĮ LT2.0, LT00 0000 0000 0000 0000"));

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
            (await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminCampaignOf(id), Campaign(goal: 200, transfer: "VšĮ LT2.0, LT00 0000 0000 0000 0000")))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminReceivedOf(id), new PledgeReceivedRequest { Received = 50 }))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var open = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (open.Goal, open.Received, open.ReceivedPercent, open.PledgedPercent).ShouldBe((200, (int?)50, 25, 40));
            open.TransferDetails.ShouldBe("VšĮ LT2.0, LT00 0000 0000 0000 0000");

            // Reached needs the payment details.
            using (var missing = await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "reached" }))
            {
                missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            using (var closed = await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "reached", PaymentDetails = "Pervedimo paskirtis: parama" }))
            {
                closed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await closed.Content.ReadAsStringAsync());
            }

            var payload = await Database.ScalarAsync<string>(
                "SELECT payload::text FROM notify.outbox WHERE kind = 'email.pledge-outcome' AND payload->>'to' = @to", ("to", email));
            payload.ShouldNotBeNull();
            payload.ShouldContain("Pervedimo paskirtis: parama");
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
                Regex.IsMatch(page, "id=\"pledge-reference\"[^>]*>[^<]*<b[^>]*>LT2-[A-Z0-9]{4}</b>").ShouldBeTrue("the page shows the payment code");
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
            (await admin.Browser.SendAsync(HttpMethod.Put, PledgeRoutes.AdminReceivedOf(id), new PledgeReceivedRequest { Received = 2000 }))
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

    /// <summary>Design 8.30.1: an administrator enters what came in against a payment code; the bar moves from pledged to received.</summary>
    [Fact]
    public async Task A_payment_against_a_code_moves_the_pledge_to_received_and_stays_received_when_it_is_withdrawn()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 1000));
            var (member, _) = await Factory.MemberAsync("Mokanti Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 20, Kind = "monthly", Months = 10 })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var reference = (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;

            // Found by the code as a bank statement may show it: never an address.
            using (var found = await admin.Browser.Client.GetAsync(PledgeRoutes.AdminPaymentOf(id, reference.Replace("-", " ", StringComparison.Ordinal).ToLowerInvariant())))
            {
                var json = await found.Content.ReadAsStringAsync();
                found.StatusCode.ShouldBe(HttpStatusCode.OK, json);
                JsonSerializer.Deserialize<PledgePaymentResponse>(json, JsonSerializerOptions.Web).ShouldBe(new PledgePaymentResponse(reference, 20, "monthly", 10, 200, 0));
                json.ShouldNotContain("@pavyzdys.test");
            }

            using (var unknown = await admin.Browser.Client.GetAsync(PledgeRoutes.AdminPaymentOf(id, "LT2-2222")))
            {
                unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            }

            using (var paid = await admin.Browser.PostAsync(PledgeRoutes.AdminPaymentsOf(id), new PledgePaymentRequest { Reference = reference, Add = 60 }))
            {
                paid.StatusCode.ShouldBe(HttpStatusCode.OK, await paid.Content.ReadAsStringAsync());
            }

            (await admin.Browser.PostAsync(PledgeRoutes.AdminPaymentsOf(id), new PledgePaymentRequest { Reference = reference, Add = -100 })).StatusCode
                .ShouldBe(HttpStatusCode.BadRequest, "never below 0");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'pledge.paid' AND target LIKE @t", ("t", "%" + id + "%"))).ShouldBe(1);

            var campaign = await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (campaign.ReceivedTotal, campaign.Outstanding, campaign.Received, campaign.Mine!.Paid).ShouldBe((60L, 140L, (int?)null, 60));
            (campaign.ReceivedPercent, campaign.PledgedPercent).ShouldBe((6, 14));

            // Only administrators.
            using (var refused = await member.PostAsync(PledgeRoutes.AdminPaymentsOf(id), new PledgePaymentRequest { Reference = reference, Add = 1 }))
            {
                refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            }

            // Withdrawn: the pledge goes, what was paid stays counted as received.
            (await member.PostAsync(PledgeRoutes.Withdraw)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var after = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (after.ReceivedTotal, after.Outstanding, after.Received, after.Count).ShouldBe((60L, 0L, (int?)60, 0));
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.25.10: a member whose pledge received money may show "Rėmėjas" on the public profile, by ticking it; one who has
    /// not supported is refused the box. The mark stays after the pledge is withdrawn, and never carries a sum.
    /// </summary>
    [Fact]
    public async Task A_member_whose_pledge_received_money_may_show_the_supporter_mark_on_the_public_profile()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 1000));
            const string name = "Remiantis Narys";
            var (member, email, profileId) = await Factory.PublicMemberAsync(name);
            using var _m = member;

            // Not yet a supporter: the box is not offered, and ticking it is refused.
            (await member.MyProfileAsync()).Supporter.ShouldBeFalse();
            using (var refused = await member.SaveFormAsync(f => f with { SupporterShown = true }))
            {
                await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "supporter.none");
            }

            // A pledge alone does not make a supporter; money against it does.
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 20, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await member.MyProfileAsync()).Supporter.ShouldBeFalse();
            var reference = (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            (await admin.Browser.PostAsync(PledgeRoutes.AdminPaymentsOf(id), new PledgePaymentRequest { Reference = reference, Add = 20 })).StatusCode.ShouldBe(HttpStatusCode.OK);
            var mine = await member.MyProfileAsync();
            (mine.Supporter, mine.SupporterShown).ShouldBe((true, false));
            (await NewBrowser().GetJsonAsync<Lt2.Api.Contracts.Me.MemberProfileResponse>(Lt2.Api.Contracts.Me.ProfileRoutes.MemberOf(profileId))).Supporter
                .ShouldBeFalse("only by the member's own choice");

            // Ticked: the public profile says so, without a sum; audited.
            (await member.SavedFormAsync(f => f with { SupporterShown = true })).SupporterShown.ShouldBeTrue();
            var visitor = NewBrowser();
            (await visitor.GetJsonAsync<Lt2.Api.Contracts.Me.MemberProfileResponse>(Lt2.Api.Contracts.Me.ProfileRoutes.MemberOf(profileId))).Supporter.ShouldBeTrue();
            var html = await visitor.Client.GetStringAsync(Lt2.Api.Contracts.Me.ProfileRoutes.Page(profileId, name), TestContext.Current.CancellationToken);
            html.ShouldContain("id=\"member-supporter\"");
            html.ShouldNotContain("20 €");
            var userId = (await Database.UserIdAsync(email)).ToString();
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'profile.supporter-on' AND target = @t", ("t", userId))).ShouldBe(1);

            // Withdrawing the pledge leaves the mark: the support was given.
            (await member.PostAsync(PledgeRoutes.Withdraw)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await visitor.GetJsonAsync<Lt2.Api.Contracts.Me.MemberProfileResponse>(Lt2.Api.Contracts.Me.ProfileRoutes.MemberOf(profileId))).Supporter.ShouldBeTrue();

            // Unticked: gone at once.
            (await member.SavedFormAsync(f => f with { SupporterShown = false })).SupporterShown.ShouldBeFalse();
            (await visitor.GetJsonAsync<Lt2.Api.Contracts.Me.MemberProfileResponse>(Lt2.Api.Contracts.Me.ProfileRoutes.MemberOf(profileId))).Supporter.ShouldBeFalse();
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.1: a reached campaign keeps its pledges for the payments, each with its address or account until it is paid in
    /// full (or its last day passed); an administrator reminds the unpaid ones, at most once in 14 days each.
    /// </summary>
    [Fact]
    public async Task Closing_reached_keeps_the_address_until_paid_and_reminds_the_unpaid_once_in_14_days()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 50));
            var (member, email) = await Factory.MemberAsync("Pasiekusi Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 80, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var reference = (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            (await admin.Browser.PostAsync(PledgeRoutes.AdminRemindOf(id))).StatusCode.ShouldBe(HttpStatusCode.Conflict, "not while open");
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "reached", PaymentDetails = "LT00 0000" })).StatusCode
                .ShouldBe(HttpStatusCode.NoContent);

            (await Database.ScalarAsync<string>("SELECT payload->>'reference' FROM notify.outbox WHERE kind = 'email.pledge-outcome' AND payload->>'to' = @to", ("to", email)))
                .ShouldBe(reference);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c AND user_id IS NOT NULL AND keep_until IS NOT NULL", ("c", id)))
                .ShouldBe(1, "kept with its account for reminders");

            (await RemindAsync(admin.Browser, id)).ShouldBe(1);
            (await Database.ScalarAsync<string>("SELECT payload->>'reference' FROM notify.outbox WHERE kind = 'email.pledge-reminder' AND payload->>'to' = @to", ("to", email)))
                .ShouldBe(reference);
            (await RemindAsync(admin.Browser, id)).ShouldBe(0, "at most once in 14 days");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'pledge.reminded' AND target LIKE @t", ("t", "%" + id + "%"))).ShouldBe(1);
            using (var refused = await member.PostAsync(PledgeRoutes.AdminRemindOf(id)))
            {
                refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            }

            (await admin.Browser.PostAsync(PledgeRoutes.AdminPaymentsOf(id), new PledgePaymentRequest { Reference = reference, Add = 30 })).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c AND user_id IS NOT NULL", ("c", id))).ShouldBe(1, "paid in part");
            (await admin.Browser.PostAsync(PledgeRoutes.AdminPaymentsOf(id), new PledgePaymentRequest { Reference = reference, Add = 50 })).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c AND email IS NULL AND normalized_email IS NULL AND user_id IS NULL AND keep_until IS NULL", ("c", id)))
                .ShouldBe(1, "paid in full: kept without its address and account");

            var closed = await NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (closed.State, closed.Sum, closed.ReceivedTotal, closed.Outstanding).ShouldBe(("closed", 80L, 80L, 0L));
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
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "reached", PaymentDetails = "LT00 0000" })).StatusCode
                .ShouldBe(HttpStatusCode.NoContent);
            await Database.ExecuteAsync("UPDATE identity.pledge SET keep_until = current_date - 1 WHERE campaign_id = @c", ("c", id));

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<IIdentityMaintenance>().PurgeExpiredAsync(CancellationToken.None);
            }

            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c AND user_id IS NULL AND keep_until IS NULL", ("c", id)))
                .ShouldBe(1, "the pledge stays for its payments, without the account");
            (await RemindAsync(admin.Browser, id)).ShouldBe(0);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    private static async Task<int> RemindAsync(TestBrowser browser, Guid id)
    {
        using var response = await browser.PostAsync(PledgeRoutes.AdminRemindOf(id));
        var json = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
        return JsonSerializer.Deserialize<PledgeRemindedResponse>(json, JsonSerializerOptions.Web)!.Sent;
    }

    /// <summary>
    /// Design 8.30.1: a bank statement's lines matched by code are previewed, then added once; a line imported again adds nothing,
    /// a code no pledge has is listed and skipped.
    /// </summary>
    [Fact]
    public async Task A_bank_statements_lines_are_previewed_then_added_once_by_their_codes()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign(goal: 1000));
            var (member, _) = await Factory.MemberAsync("Išrašo Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 100, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var reference = (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            var unknown = reference == "LT2-2222" ? "LT2-3333" : "LT2-2222";
            var request = new PledgeImportRequest
            {
                Lines =
                [
                    new PledgeImportLine { Key = new string('a', 64), Reference = reference, Euros = 25 },
                    new PledgeImportLine { Key = new string('b', 64), Reference = reference.ToLowerInvariant(), Euros = 15 },
                    new PledgeImportLine { Key = new string('c', 64), Reference = unknown, Euros = 9 },
                ],
            };

            var preview = await ImportAsync(admin.Browser, id, request);
            preview.ShouldBe(new PledgeImportResponse(["new", "new", "unknown"], 2, 40), new ImportComparer());
            (await PaidAsync()).ShouldBe(0, "a preview adds nothing");

            var applied = await ImportAsync(admin.Browser, id, request with { Apply = true });
            applied.ShouldBe(new PledgeImportResponse(["added", "added", "unknown"], 2, 40), new ImportComparer());
            (await PaidAsync()).ShouldBe(40);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'pledge.imported' AND target LIKE @t", ("t", "%" + id + "%"))).ShouldBe(1);

            var again = await ImportAsync(admin.Browser, id, request with { Apply = true });
            again.ShouldBe(new PledgeImportResponse(["already", "already", "unknown"], 0, 0), new ImportComparer());
            (await PaidAsync()).ShouldBe(40, "the same lines are not added twice");

            (await admin.Browser.PostAsync(PledgeRoutes.AdminImportOf(id), new PledgeImportRequest { Lines = [new PledgeImportLine { Key = "not-a-hash", Reference = reference, Euros = 5 }] }))
                .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using (var refused = await member.PostAsync(PledgeRoutes.AdminImportOf(id), request))
            {
                refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            }

            Task<int> PaidAsync() => Database.ScalarAsync<int>("SELECT paid FROM identity.pledge WHERE campaign_id = @c", ("c", id));
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    private static async Task<PledgeImportResponse> ImportAsync(TestBrowser browser, Guid id, PledgeImportRequest request)
    {
        using var response = await browser.PostAsync(PledgeRoutes.AdminImportOf(id), request);
        var json = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
        return JsonSerializer.Deserialize<PledgeImportResponse>(json, JsonSerializerOptions.Web)!;
    }

    private sealed class ImportComparer : IEqualityComparer<PledgeImportResponse>
    {
        public bool Equals(PledgeImportResponse? x, PledgeImportResponse? y) =>
            x is not null && y is not null && x.Statuses.SequenceEqual(y.Statuses) && x.Added == y.Added && x.Euros == y.Euros;

        public int GetHashCode(PledgeImportResponse obj) => obj.Added;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex Antiforgery();
}
