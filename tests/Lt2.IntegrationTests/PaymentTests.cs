using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts.Pledges;
using Lt2.Identity;
using Lt2.Identity.Application.Pledges;
using PaymentRules = Lt2.Identity.Domain.PaymentRules;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lt2.IntegrationTests;

/// <summary>
/// A stand-in for Paysera's API that never leaves the process: it makes orders, answers what a test says was paid on each, and
/// can be made to fail. No test calls the real Paysera.
/// </summary>
internal sealed class FakePaysera : IPaymentProvider
{
    public const string Secret = "testo-slaptas-raktas";

    public ConcurrentDictionary<string, (string Reference, long Cents)> Orders { get; } = new();

    public ConcurrentDictionary<string, long> Paid { get; } = new();

    public ConcurrentDictionary<string, PaymentPayer> Payers { get; } = new();

    public ConcurrentDictionary<string, string> Returns { get; } = new();

    public bool Down { get; set; }

    public bool IsConfigured => true;

    public string? WebhookSecret => Secret;

    public Task<Result<ProviderPayment>> CreateAsync(string reference, long cents, PaymentAddresses urls, PaymentPayer payer, CancellationToken cancellationToken)
    {
        if (Down)
        {
            return Task.FromResult<Result<ProviderPayment>>(Error.Conflict("pledge.payment-unavailable"));
        }

        var id = Guid.NewGuid().ToString();
        Orders[id] = (reference, cents);
        Payers[id] = payer;
        Returns[id] = urls.Success;
        return Task.FromResult<Result<ProviderPayment>>(new ProviderPayment(id, "https://pay.paysera.test/" + id));
    }

    public Task<Result<ProviderOrder>> OrderAsync(string orderId, CancellationToken cancellationToken) =>
        Task.FromResult<Result<ProviderOrder>>(Down || !Orders.TryGetValue(orderId, out var order)
            ? Error.Conflict("pledge.payment-unavailable")
            : new ProviderOrder(orderId, order.Reference, Paid.GetValueOrDefault(orderId)));

    /// <summary>The order made for a payment reference, as the test finds it.</summary>
    public string OrderOf(long cents) => Orders.Single(o => o.Value.Cents == cents && !Paid.ContainsKey(o.Key)).Key;
}

/// <summary>The web application with <see cref="FakePaysera"/> in place of "not configured".</summary>
public sealed class PayseraFactory(DatabaseFixture database) : Lt2Factory(database)
{
    internal FakePaysera Paysera { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        // What the worker knows of Paysera for the monthly emails: the client, never its secret.
        builder.UseSetting("Paysera:ClientId", "testo-klientas");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPaymentProvider>();
            services.AddSingleton<IPaymentProvider>(Paysera);
        });
    }
}

/// <summary>
/// Design 8.30.5 over HTTP: paying a pledge, or support without one, through Paysera. Without a configured project nothing offers
/// it and the webhook refuses everything; with one (a stand-in here) the button makes an order for what is due, and only a
/// webhook signed with the client secret counts money, and only what Paysera answers when the order is read back, once.
/// </summary>
public sealed class PaymentTests(DatabaseFixture database) : ApiTest(database)
{
    private static readonly Lock FactoryGate = new();
    private static PayseraFactory? _paysera;

    /// <summary>One for the whole run, like <see cref="ApiTest.Factory"/>; each test starts from no open campaign.</summary>
    private PayseraFactory Paysera
    {
        get
        {
            lock (FactoryGate)
            {
                return _paysera ??= new PayseraFactory(Database);
            }
        }
    }

    private static PledgeCampaignRequest Campaign() => new()
    {
        Title = "Serveris metams", Text = "Lėšos serveriui ir pašto siuntimui.", Goal = 1000,
    };

    private Task NoOpenCampaignAsync() =>
        Database.ExecuteAsync("DELETE FROM identity.payment_callback; DELETE FROM identity.pledge_request; DELETE FROM identity.pledge; DELETE FROM identity.pledge_campaign WHERE closed_at IS NULL;");

    private static async Task<Guid> OpenAsync(TestBrowser admin, PledgeCampaignRequest request)
    {
        using var opened = await admin.PostAsync(PledgeRoutes.AdminCampaigns, request);
        opened.StatusCode.ShouldBe(HttpStatusCode.Created, await opened.Content.ReadAsStringAsync());
        return (await opened.Content.ReadFromJsonAsync<PledgeCampaignCreatedResponse>())!.Id;
    }

    /// <summary>Paysera's webhook as Paysera sends it: no Origin, no antiforgery token, the body signed with <paramref name="secret"/>.</summary>
    private static async Task<HttpStatusCode> WebhookAsync(HttpClient client, string orderId, string? secret = FakePaysera.Secret, string? callbackId = null)
    {
        var body = Encoding.UTF8.GetBytes($$$"""{"event":{"type":"order","name":"amount_paid_updated"},"order":{"paysera_order_id":"{{{orderId}}}","merchant_order_id":"LT2P-0","status":"paid"}}""");
        using var request = new HttpRequestMessage(HttpMethod.Post, PledgeRoutes.PayseraWebhook) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        if (secret is not null)
        {
            request.Headers.Add("X-Paysera-Signature", PaymentRules.Sign(body, secret));
        }

        request.Headers.Add("X-Paysera-Callback-Id", callbackId ?? Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> PayLinkAsync(TestBrowser admin, Guid id) => await admin.PostAsync(PledgeRoutes.AdminPayLinkOf(id));

    private static async Task<int> SentAsync(TestBrowser admin, Guid id)
    {
        using var response = await PayLinkAsync(admin, id);
        var json = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
        return (await response.Content.ReadFromJsonAsync<PledgePayLinkResponse>())!.Sent;
    }

    private Task<long> AsksAsync(string reference) => Database.ScalarAsync<long>(
        "SELECT count(*) FROM notify.outbox WHERE kind = 'email.pledge-reminder' AND payload->>'reference' = @r", ("r", reference));

    /// <summary>
    /// Design 8.30.2, 8.30.5: a member who pledged pays on the campaign's page while it is open, while it awaits its outcome and after a
    /// reached closing, and changes the pledge only while it is open; after an unreached closing nobody is offered to pay or to support.
    /// </summary>
    [Theory]
    [InlineData("reached")]
    [InlineData("not-reached")]
    public async Task A_members_page_offers_to_pay_a_pledge_until_the_campaign_closes_unreached(string outcome)
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            var (member, _) = await Paysera.MemberAsync("Mokanti Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 20, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            async Task ShouldShowAsync(string when, int pay, int mine, int change, bool gift)
            {
                Paysera.Services.GetRequiredService<PledgeCampaignMemo>().Clear(); // changed in the table and through the other host
                var page = await member.Client.GetStringAsync(PledgeRoutes.Page);
                Regex.Count(page, "id=\"pledge-pay-online-form\"").ShouldBe(pay, when);
                Regex.Count(page, "id=\"pledge-mine\"").ShouldBe(mine, when);
                Regex.Count(page, "id=\"pledge-pay-change\"").ShouldBe(change, when);
                page.Contains("id=\"pledge-gift-form\"", StringComparison.Ordinal).ShouldBe(gift, when);
                page.Contains("LT71 3500 0100 0101 3860", StringComparison.Ordinal).ShouldBe(gift, when); // the account for a transfer
            }

            await ShouldShowAsync("open", 1, 1, 1, gift: true);
            await Database.ExecuteAsync("UPDATE identity.pledge_campaign SET last_day = current_date - 2 WHERE id = @c", ("c", id));
            await ShouldShowAsync("awaiting", 1, 1, 0, gift: true);
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = outcome })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var reached = outcome == "reached";
            await ShouldShowAsync(outcome, reached ? 1 : 0, reached ? 1 : 0, 0, gift: reached);
        }
        finally
        {
            await NoOpenCampaignAsync();
            await Database.ExecuteAsync("DELETE FROM identity.pledge_campaign WHERE title = 'Serveris metams'");
        }
    }

    /// <summary>
    /// Design 8.30.1 (owner, 2026-12-05): once pledges and what came in make the goal, an administrator asks the unpaid to pay
    /// while the campaign stays open, at most once in 14 days each; from then the campaign closes only reached, a new pledge's
    /// confirmation asks for the payment, and a monthly pledge gets its month's ask a calendar month after the last.
    /// </summary>
    [Fact]
    public async Task Once_the_goal_is_reached_the_unpaid_are_asked_to_pay_while_open_and_monthly_pledges_each_month()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign() with { Goal = 100 });
            var (once, _) = await host.MemberAsync("Vienkartinė Narė");
            using var _o = once;
            (await once.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 40, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            using (var early = await PayLinkAsync(admin.Browser, id))
            {
                await early.ShouldBeProblemAsync(HttpStatusCode.Conflict, "pledge.goal-not-reached");
            }

            var (monthly, _) = await host.MemberAsync("Mėnesinė Narė");
            using var _mo = monthly;
            (await monthly.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 20, Kind = "monthly", Months = 3 })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var onceCode = (await once.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            var monthlyCode = (await monthly.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            (await admin.Browser.GetJsonAsync<List<PledgeCampaignResponse>>(PledgeRoutes.AdminCampaigns)).Single(c => c.Id == id).GoalReached.ShouldBeTrue();

            (await SentAsync(admin.Browser, id)).ShouldBe(2);
            (await AsksAsync(onceCode)).ShouldBe(1);
            (await Database.ScalarAsync<string>("SELECT payload->>'payPath' FROM notify.outbox WHERE kind = 'email.pledge-reminder' AND payload->>'reference' = @r", ("r", onceCode)))
                .ShouldBe("/parama#" + onceCode);
            (await Database.ScalarAsync<string>("SELECT payload->>'path' FROM notify.outbox WHERE kind = 'email.pledge-reminder' AND payload->>'reference' = @r", ("r", onceCode)))
                .ShouldBe("/parama", "every ask says how to withdraw the pledge (owner, 2026-12-14)");
            (await SentAsync(admin.Browser, id)).ShouldBe(0, "at most once in 14 days");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'pledge.link-sent' AND target LIKE @t", ("t", "%" + id + "%"))).ShouldBe(2);
            var after = (await admin.Browser.GetJsonAsync<List<PledgeCampaignResponse>>(PledgeRoutes.AdminCampaigns)).Single(c => c.Id == id);
            (after.State, after.PayLinkSentOn).ShouldBe(("open", (DateOnly?)VilniusTime.Today(TimeProvider.System)));

            // Paid in full: asked no more.
            await Database.ExecuteAsync("UPDATE identity.pledge SET paid = 40, reminded_at = now() - interval '15 days' WHERE reference = @r", ("r", onceCode));
            await Database.ExecuteAsync("UPDATE identity.pledge SET reminded_at = now() - interval '15 days' WHERE reference = @r", ("r", monthlyCode));
            (await SentAsync(admin.Browser, id)).ShouldBe(1, "only the unpaid");
            (await AsksAsync(onceCode)).ShouldBe(1);

            // A pledge made now is asked at once in its confirmation.
            var (late, lateEmail) = await host.MemberAsync("Vėlyva Narė");
            using var _l = late;
            (await late.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 10, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await Database.ScalarAsync<string>("SELECT payload->>'goalReached' FROM notify.outbox WHERE kind = 'email.pledge-confirmed' AND payload->>'to' = @to", ("to", lateEmail)))
                .ShouldBe("true");

            // The monthly ask: a calendar month after the last one, only for the monthly pledge.
            await using (var scope = host.Services.CreateAsyncScope())
            {
                (await scope.ServiceProvider.GetRequiredService<IPledgeMonthly>().SendAsync(CancellationToken.None)).ShouldBe(0, "not a month yet");
                await Database.ExecuteAsync("UPDATE identity.pledge SET reminded_at = now() - interval '32 days' WHERE campaign_id = @c", ("c", id));
                (await scope.ServiceProvider.GetRequiredService<IPledgeMonthly>().SendAsync(CancellationToken.None)).ShouldBe(1);
            }

            (await Database.ScalarAsync<string>(
                "SELECT payload->>'monthly' FROM notify.outbox WHERE kind = 'email.pledge-reminder' AND payload->>'reference' = @r ORDER BY created_at DESC LIMIT 1", ("r", monthlyCode)))
                .ShouldBe("true");
            (await Database.ScalarAsync<string>(
                "SELECT payload->>'path' FROM notify.outbox WHERE kind = 'email.pledge-reminder' AND payload->>'reference' = @r ORDER BY created_at DESC LIMIT 1", ("r", monthlyCode)))
                .ShouldBe("/parama");

            // Once asked, the campaign closes only reached.
            using (var refused = await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "not-reached" }))
            {
                await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "pledge.link-sent");
            }

            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "reached" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await SentAsync(admin.Browser, id)).ShouldBe(0, "the outcome email just asked");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    private Task<int> PaidAsync(Guid campaign) => Database.ScalarAsync<int>("SELECT coalesce(sum(paid), 0)::int FROM identity.pledge WHERE campaign_id = @c", ("c", campaign));

    [Fact]
    public async Task Without_a_Paysera_project_nothing_offers_paying_through_it_and_the_webhook_refuses_everything()
    {
        var admin = await AdministratorAsync();
        await NoOpenCampaignAsync();
        try
        {
            await OpenAsync(admin.Browser, Campaign());
            using var visitor = NewBrowser();
            (await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).PaysOnline.ShouldBeFalse();
            using (var refused = await visitor.PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Euros = 10 }))
            {
                await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "pledge.payment-unavailable");
            }

            (await WebhookAsync(Factory.CreateClient(), "bet-kas")).ShouldBe(HttpStatusCode.Unauthorized);
            var page = await visitor.Client.GetStringAsync(PledgeRoutes.Page);
            page.ShouldNotContain("pledge-pay-code");
            page.ShouldNotContain("pledge-gift-form");
            page.ShouldContain("LT71 3500 0100 0101 3860", customMessage: "a bank transfer needs no Paysera project");
            page.ShouldNotContain("pledge-transfer-note", customMessage: "there is no \"Mokėti\" to point to");
            page.ShouldContain("data-share=\"/parama\"", customMessage: "\"Dalintis\" (design 8.11.5)");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    [Fact]
    public async Task A_member_pays_a_pledge_through_Paysera_and_only_the_signed_webhook_counts_what_Paysera_says_was_paid_once()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            var (member, _) = await host.MemberAsync("Remianti Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 50, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

            var campaign = await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            campaign.PaysOnline.ShouldBeTrue();
            campaign.Mine!.PayNow.ShouldBe(50);
            var reference = campaign.Mine.Reference;
            var mine = await member.Client.GetStringAsync(PledgeRoutes.Page);
            mine.ShouldContain("id=\"pledge-pay-change\"", customMessage: "\"Keisti pažadą\" sits by the pay button (owner, 2026-12-06)");
            mine.ShouldContain("pledge-forms--by-pay");
            mine.IndexOf("id=\"pledge-pay-online\"", StringComparison.Ordinal).ShouldBeLessThan(mine.IndexOf("id=\"pledge-progress\"", StringComparison.Ordinal),
                "the pay button stands at the top, above the bar, where a post lands (owner, 2026-12-06)");
            mine.ShouldNotContain("id=\"pledge-action-pledge\"", customMessage: "no second \"Keisti pažadą\" under it");
            mine.ShouldContain("id=\"pledge-member-withdraw-more\"", customMessage: "withdrawing is a disclosure of its own, then a confirming button");
            Regex.Count(mine, Regex.Escape(reference)).ShouldBe(1, "the pledge's code is not shown, only carried in the pay form");
            mine.ShouldContain($"name=\"PayMine.Reference\" value=\"{reference}\"");
            (await Database.ScalarAsync<string>("SELECT payload->>'payPath' FROM notify.outbox WHERE kind = 'email.pledge-confirmed' AND payload->>'reference' = @r", ("r", reference)))
                .ShouldBe("/parama#" + reference, "the confirmation email links to paying with the code after the #");

            string url;
            using (var started = await member.PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Reference = reference.ToLowerInvariant() }))
            {
                started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
                url = (await started.Content.ReadFromJsonAsync<PledgePayResponse>())!.PaymentUrl;
            }

            var order = host.Paysera.OrderOf(5000);
            url.ShouldBe("https://pay.paysera.test/" + order);
            host.Paysera.Payers[order].Name.ShouldBe("Remianti Narė", "a member's name and address are filled in on Paysera's page");
            host.Paysera.Payers[order].Email.ShouldNotBeNullOrEmpty();
            (await Database.ScalarAsync<string>("SELECT reference FROM identity.pledge_payment WHERE order_id = @o", ("o", order))).ShouldBe(reference);
            (await PaidAsync(id)).ShouldBe(0, "starting a payment counts nothing");

            var paysera = host.CreateClient();
            (await WebhookAsync(paysera, order, secret: null)).ShouldBe(HttpStatusCode.Unauthorized);
            (await WebhookAsync(paysera, order, secret: "kitas")).ShouldBe(HttpStatusCode.Unauthorized);
            (await WebhookAsync(paysera, order)).ShouldBe(HttpStatusCode.OK);
            (await PaidAsync(id)).ShouldBe(0, "a signed webhook counts only what Paysera says was paid");

            host.Paysera.Paid[order] = 5000;
            (await WebhookAsync(paysera, "kita-uzsakymo-id", callbackId: "cb-0")).ShouldBe(HttpStatusCode.OK);
            (await PaidAsync(id)).ShouldBe(0, "a webhook naming no order of ours counts nothing");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.payment_callback WHERE id = 'cb-0'"))
                .ShouldBe(0, "a callback that named none of our orders is not kept, so its resend can still count");

            // Paysera cannot be read: 503, and the same callback counts once Paysera answers again.
            host.Paysera.Down = true;
            (await WebhookAsync(paysera, order, callbackId: "cb-1")).ShouldBe(HttpStatusCode.ServiceUnavailable);
            host.Paysera.Down = false;
            (await WebhookAsync(paysera, order, callbackId: "cb-1")).ShouldBe(HttpStatusCode.OK);
            (await PaidAsync(id)).ShouldBe(50);
            (await WebhookAsync(paysera, order, callbackId: "cb-1")).ShouldBe(HttpStatusCode.OK);
            (await WebhookAsync(paysera, order, callbackId: "cb-2")).ShouldBe(HttpStatusCode.OK);
            (await PaidAsync(id)).ShouldBe(50, "a repeated or later webhook for the same payment counts it once");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'pledge.paid-online' AND target = @t", ("t", "pledge-campaign:" + id))).ShouldBe(1);
            (await Database.ScalarAsync<string?>("SELECT supporter_since::text FROM identity.profile p JOIN identity.pledge g ON g.user_id = p.user_id WHERE g.reference = @r", ("r", reference)))
                .ShouldNotBeNull("money against a member's pledge makes the member a supporter");

            campaign = await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (campaign.Mine!.Paid, campaign.Mine.PayNow, campaign.ReceivedTotal).ShouldBe((50, 0, 50L));
            using (var again = await member.PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Reference = reference }))
            {
                await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "pledge.paid-in-full");
            }

            using (var unknown = await member.PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Reference = "LT2-2222" }))
            {
                await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "pledge.reference");
            }
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    [Fact]
    public async Task Support_without_a_pledge_through_Paysera_counts_as_received_without_a_code()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            using var visitor = host.NewBrowser();
            using (var refused = await visitor.PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Euros = 0 }))
            {
                refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            using (var started = await visitor.PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Euros = 25 }))
            {
                started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
            }

            var order = host.Paysera.OrderOf(2500);
            host.Paysera.Payers[order].ShouldBe(PaymentPayer.None, "nothing about a visitor is sent");
            var paymentReference = (await Database.ScalarAsync<string>("SELECT payment_reference FROM identity.pledge_payment WHERE order_id = @o", ("o", order)))!;
            host.Paysera.Returns[order].ShouldEndWith("/parama?apmoketa=" + paymentReference, Case.Sensitive, "back from Paysera with the payment's own reference");
            (await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.CampaignWithPayment(paymentReference))).PaymentReceived.ShouldBe(false);
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/parama?apmoketa=" + paymentReference)).ShouldContain("Laukiame mokėjimo patvirtinimo");
            (await visitor.Client.GetStringAsync("/parama?apmoketa=" + paymentReference)).ShouldContain("data-payment-check=\"/api/v1/pledges/campaign?payment=" + paymentReference + "\"",
                customMessage: "the page asks again by itself until the payment is counted (owner, 2026-12-06)");
            host.Paysera.Paid[order] = 2500;
            (await WebhookAsync(host.CreateClient(), order)).ShouldBe(HttpStatusCode.OK);
            (await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.CampaignWithPayment(paymentReference))).PaymentReceived.ShouldBe(true);
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/parama?apmoketa=" + paymentReference)).ShouldContain("Mokėjimą gavome ir įskaitėme");
            (await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.CampaignWithPayment("LT2P-nera"))).PaymentReceived.ShouldBeNull();
            var campaign = await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (campaign.Received, campaign.ReceivedTotal).ShouldBe(((int?)25, 25L));
            (await Database.ScalarAsync<string?>("SELECT reference FROM identity.pledge_payment WHERE order_id = @o", ("o", order))).ShouldBeNull();
            campaign.Gave.ShouldBeFalse("a visitor is not known");

            // A signed-in member's gift, once paid, hides the strip on this campaign and makes them a supporter (owner, 2026-12-05).
            var (member, _) = await host.MemberAsync("Dosni Narė");
            using var _m = member;
            using (var started = await member.PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Euros = 15 }))
            {
                started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
            }

            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Gave.ShouldBeFalse("not paid yet");
            // Owner, 2026-12-28 (design 8.30.3): one line above every page; on the visitor's front page the bar with its sums, after the head.
            const string line = "<section class=\"pledge-strip pledge-strip--line\"";
            (await member.Client.GetStringAsync("/")).ShouldContain(line);
            (await visitor.Client.GetStringAsync("/darbotvarke")).ShouldContain(line);
            var front = await visitor.Client.GetStringAsync("/");
            front.ShouldNotContain("pledge-strip--line");
            Regex.Count(front, "id=\"pledge-strip\"").ShouldBe(1);
            front.IndexOf("id=\"pledge-strip\"", StringComparison.Ordinal).ShouldBeGreaterThan(front.IndexOf("<h1", StringComparison.Ordinal));
            var gift = host.Paysera.OrderOf(1500);
            host.Paysera.Paid[gift] = 1500;
            (await WebhookAsync(host.CreateClient(), gift)).ShouldBe(HttpStatusCode.OK);
            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Gave.ShouldBeTrue();
            var giftReference = (await Database.ScalarAsync<string>("SELECT payment_reference FROM identity.pledge_payment WHERE order_id = @o", ("o", gift)))!;
            (await member.Client.GetStringAsync("/parama?apmoketa=" + giftReference)).ShouldContain("id=\"pledge-offer-supporter\"",
                customMessage: "back from a counted payment, \"Rėmėjas\" is offered (owner, 2026-12-06)");
            (await visitor.Client.GetStringAsync("/parama?apmoketa=" + giftReference)).ShouldNotContain("pledge-offer-supporter");

            // Ticking the box there switches the mark on at once, and unticking it off (owner, 2026-12-06); the box stays.
            var offered = await member.Client.GetStringAsync("/parama?apmoketa=" + giftReference);
            Regex.Match(offered, "<input[^>]*id=\"pledge-supporter-box\"[^>]*>").Value.ShouldNotContain("checked");
            offered.ShouldNotContain("data-payment-check", customMessage: "counted already: nothing to wait for");
            async Task<string> TickAsync(string page, bool tick)
            {
                var fields = new Dictionary<string, string>
                {
                    ["_handler"] = "pledge-supporter",
                    ["__RequestVerificationToken"] = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value,
                };
                if (tick)
                {
                    fields["Supporter.Shown"] = "true";
                }

                using var posted = await member.Client.PostAsync("/parama?apmoketa=" + giftReference, new FormUrlEncodedContent(fields));
                var answer = await posted.Content.ReadAsStringAsync();
                posted.StatusCode.ShouldBe(HttpStatusCode.OK, answer);
                answer.ShouldContain("id=\"pledge-supporter-saved\"", customMessage: Regex.Match(answer, "<p class=\"field__error\"[^<]*").Value);
                return answer;
            }

            var on = await TickAsync(offered, tick: true);
            Regex.Match(on, "<input[^>]*id=\"pledge-supporter-box\"[^>]*>").Value.ShouldContain("checked");
            (await member.MyProfileAsync()).SupporterShown.ShouldBeTrue();
            var off = await TickAsync(on, tick: false);
            Regex.Match(off, "<input[^>]*id=\"pledge-supporter-box\"[^>]*>").Value.ShouldNotContain("checked");
            (await member.MyProfileAsync()).SupporterShown.ShouldBeFalse();
            (await admin.Browser.GetJsonAsync<List<PledgeCampaignResponse>>(PledgeRoutes.AdminCampaigns)).Single(c => c.Id == id).ReceivedEntries
                .Select(e => (e.Euros, e.Source)).ShouldBe([(15, "paysera"), (25, "paysera")], "each gift through Paysera is an entry of its own");
            (await member.Client.GetStringAsync("/")).ShouldNotContain("id=\"pledge-strip\"");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.profile p JOIN identity.pledge_payment g ON g.user_id = p.user_id WHERE g.order_id = @o AND p.supporter_since IS NOT NULL", ("o", gift)))
                .ShouldBe(1);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    [Fact]
    public async Task The_page_offers_paying_by_code_and_without_a_pledge_and_says_what_happens_after_Paysera()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            await OpenAsync(admin.Browser, Campaign());
            using var visitor = host.NewBrowser();
            var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync(PledgeRoutes.Page));
            page.ShouldContain("id=\"pledge-pay-code-form\"");
            Regex.IsMatch(page, "<section[^>]*id=\"pledge-pay-code\"[^>]*hidden").ShouldBeTrue("the email link's card shows only once its script fills the code in");
            page.ShouldContain("id=\"pledge-pay-plain-form\"", customMessage: "without script, a card in <noscript> asks for the code");
            page.ShouldContain("id=\"pledge-gift-form\"");
            page.ShouldContain("id=\"pledge-transfer-note\"", customMessage: "a bank transfer is not counted to a pledge");
            page.ShouldNotContain("id=\"pledge-returned\"");

            var back = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync(PledgeRoutes.Paid));
            back.ShouldContain("id=\"pledge-returned\"");
            back.ShouldContain("Laukiame mokėjimo patvirtinimo");
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync(PledgeRoutes.PayFailed)).ShouldContain("Mokėjimas neatliktas");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>A pledge paid through Paysera as far as <paramref name="cents"/> (what Paysera reports paid on the order), counted by the webhook.</summary>
    private async Task PayPledgeAsync(PayseraFactory host, TestBrowser payer, string reference, long cents)
    {
        using (var started = await payer.PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Reference = reference }))
        {
            started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
        }

        var order = (await Database.ScalarAsync<string>(
            "SELECT order_id FROM identity.pledge_payment WHERE reference = @r ORDER BY created_at DESC LIMIT 1", ("r", reference)))!;
        host.Paysera.Paid[order] = cents;
        (await WebhookAsync(host.CreateClient(), order)).ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>
    /// Design 8.30.1: money against a pledge moves it on the bar from pledged to received; withdrawn, what was paid stays received,
    /// as an entry of "Gauta be pažado" that says where it came from. A gift through Paysera is such an entry too.
    /// </summary>
    [Fact]
    public async Task A_paid_pledge_moves_to_received_and_stays_received_as_an_entry_when_it_is_withdrawn()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            var (member, _) = await host.MemberAsync("Mokanti Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 20, Kind = "monthly", Months = 10 })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var reference = (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            await PayPledgeAsync(host, member, reference, 6000);

            var campaign = await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (campaign.ReceivedTotal, campaign.Outstanding, campaign.Received, campaign.Mine!.Paid).ShouldBe((60L, 140L, (int?)null, 60));
            (campaign.ReceivedPercent, campaign.PledgedPercent).ShouldBe((6, 14));

            using (var refused = await member.PostAsync(PledgeRoutes.AdminReceivedOf(id), new PledgeReceivedRequest { Euros = 1, Note = "Bandymas" }))
            {
                refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden, "only administrators");
            }

            // Withdrawn: the pledge goes, what was paid stays counted as received, as an entry.
            (await member.PostAsync(PledgeRoutes.Withdraw, new PledgeWithdrawRequest { CampaignId = id })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var after = await host.NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (after.ReceivedTotal, after.Outstanding, after.Received, after.Count).ShouldBe((60L, 0L, (int?)60, 0));

            // A correction takes off at most what was received.
            (await admin.Browser.PostAsync(PledgeRoutes.AdminReceivedOf(id), new PledgeReceivedRequest { Euros = -100, Note = "Klaidos taisymas" }))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var entries = (await admin.Browser.GetJsonAsync<List<PledgeCampaignResponse>>(PledgeRoutes.AdminCampaigns)).Single(c => c.Id == id);
            entries.Received.ShouldBe(0);
            entries.ReceivedEntries.Select(e => (e.Euros, e.Source, e.Note)).ShouldBe([(-60, "admin", "Klaidos taisymas"), (60, "withdrawn", (string?)null)]);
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
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            var campaign = await OpenAsync(admin.Browser, Campaign());
            const string name = "Remiantis Narys";
            var (member, email, profileId) = await host.PublicMemberAsync(name);
            using var _m = member;

            // Not yet a supporter: the box is not offered, and ticking it is refused.
            (await member.MyProfileAsync()).Supporter.ShouldBeFalse();
            using (var refused = await member.SaveFormAsync(f => f with { SupporterShown = true }))
            {
                await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "supporter.none");
            }

            using (var refused = await member.PostAsync(PledgeRoutes.Supporter, new PledgeSupporterRequest { Shown = true }))
            {
                await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "supporter.none");
            }

            // A pledge alone does not make a supporter; money against it does.
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 20, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await member.MyProfileAsync()).Supporter.ShouldBeFalse();
            var reference = (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            await PayPledgeAsync(host, member, reference, 2000);
            var mine = await member.MyProfileAsync();
            (mine.Supporter, mine.SupporterShown).ShouldBe((true, false));
            var visitor = host.NewBrowser();
            (await visitor.GetJsonAsync<Lt2.Api.Contracts.Me.MemberProfileResponse>(Lt2.Api.Contracts.Me.ProfileRoutes.MemberOf(profileId))).Supporter
                .ShouldBeFalse("only by the member's own choice");

            // Ticked: the public profile says so, without a sum; audited.
            (await member.SavedFormAsync(f => f with { SupporterShown = true })).SupporterShown.ShouldBeTrue();
            (await visitor.GetJsonAsync<Lt2.Api.Contracts.Me.MemberProfileResponse>(Lt2.Api.Contracts.Me.ProfileRoutes.MemberOf(profileId))).Supporter.ShouldBeTrue();
            var html = await visitor.Client.GetStringAsync(Lt2.Api.Contracts.Me.ProfileRoutes.Page(profileId, name), TestContext.Current.CancellationToken);
            html.ShouldContain("id=\"member-supporter\"");
            html.ShouldNotContain("20 €");
            var userId = (await Database.UserIdAsync(email)).ToString();
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'profile.supporter-on' AND target = @t", ("t", userId))).ShouldBe(1);

            // Withdrawing the pledge leaves the mark: the support was given.
            (await member.PostAsync(PledgeRoutes.Withdraw, new PledgeWithdrawRequest { CampaignId = campaign })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await visitor.GetJsonAsync<Lt2.Api.Contracts.Me.MemberProfileResponse>(Lt2.Api.Contracts.Me.ProfileRoutes.MemberOf(profileId))).Supporter.ShouldBeTrue();

            // Unticked: gone at once.
            (await member.SavedFormAsync(f => f with { SupporterShown = false })).SupporterShown.ShouldBeFalse();
            (await visitor.GetJsonAsync<Lt2.Api.Contracts.Me.MemberProfileResponse>(Lt2.Api.Contracts.Me.ProfileRoutes.MemberOf(profileId))).Supporter.ShouldBeFalse();

            // The page's box after a counted payment (owner, 2026-12-06) switches it on again, audited the same way; a visitor may not.
            (await member.PostAsync(PledgeRoutes.Supporter, new PledgeSupporterRequest { Shown = true })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await member.MyProfileAsync()).SupporterShown.ShouldBeTrue();
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'profile.supporter-on' AND target = @t", ("t", userId))).ShouldBe(2);
            (await member.PostAsync(PledgeRoutes.Supporter, new PledgeSupporterRequest { Shown = true })).StatusCode.ShouldBe(HttpStatusCode.NoContent, "already on: nothing changes");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'profile.supporter-on' AND target = @t", ("t", userId))).ShouldBe(2);
            (await visitor.PostAsync(PledgeRoutes.Supporter, new PledgeSupporterRequest { Shown = true })).StatusCode.ShouldBeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>Design 8.30.5: a payment started at Paysera and never paid goes with the daily clean-up after 7 days; a paid one stays.</summary>
    [Fact]
    public async Task A_payment_never_paid_goes_after_seven_days_and_a_paid_one_stays()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            await OpenAsync(admin.Browser, Campaign());
            async Task<string> StartAsync(int euros)
            {
                using var started = await host.NewBrowser().PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Euros = euros });
                started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
                return host.Paysera.OrderOf(PaymentRules.Cents(euros));
            }

            var unpaid = await StartAsync(17);
            var paid = await StartAsync(18);
            var recent = await StartAsync(19);
            host.Paysera.Paid[paid] = 1800;
            (await WebhookAsync(host.CreateClient(), paid)).ShouldBe(HttpStatusCode.OK);
            await Database.ExecuteAsync("UPDATE identity.pledge_payment SET created_at = now() - interval '8 days' WHERE order_id IN (@a, @b)", ("a", unpaid), ("b", paid));
            await Database.ExecuteAsync("UPDATE identity.pledge_payment SET created_at = now() - interval '6 days' WHERE order_id = @c", ("c", recent));

            await using (var scope = host.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<IIdentityMaintenance>().PurgeExpiredAsync(CancellationToken.None);
            }

            Task<long> KeptAsync(string order) => Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge_payment WHERE order_id = @o", ("o", order));
            (await KeptAsync(unpaid)).ShouldBe(0, "never paid, 8 days old");
            (await KeptAsync(paid)).ShouldBe(1, "paid: kept with the campaign");
            (await KeptAsync(recent)).ShouldBe(1, "never paid, 6 days old");
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.5: a callback whose order Paysera did not yet report paid is not kept, so Paysera's resend of it still counts;
    /// one that counted is kept, and its repeat changes nothing.
    /// </summary>
    [Fact]
    public async Task A_callback_that_counted_nothing_is_not_kept_and_its_resend_counts()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            using (var started = await host.NewBrowser().PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Euros = 35 }))
            {
                started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
            }

            var order = host.Paysera.OrderOf(3500);
            var callback = "cb-" + Guid.NewGuid().ToString("N");
            var paysera = host.CreateClient();
            (await WebhookAsync(paysera, order, callbackId: callback)).ShouldBe(HttpStatusCode.OK);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.payment_callback WHERE id = @c", ("c", callback))).ShouldBe(0, "nothing was paid yet");

            host.Paysera.Paid[order] = 3500;
            (await WebhookAsync(paysera, order, callbackId: callback)).ShouldBe(HttpStatusCode.OK);
            (await host.NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Received.ShouldBe(35, "the resend counted");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.payment_callback WHERE id = @c", ("c", callback))).ShouldBe(1);

            host.Paysera.Paid[order] = 7000;
            (await WebhookAsync(paysera, order, callbackId: callback)).ShouldBe(HttpStatusCode.OK);
            (await host.NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Received.ShouldBe(35, "a handled callback's repeat changes nothing");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'pledge.paid-online' AND target = @t", ("t", "pledge-campaign:" + id))).ShouldBe(1);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.5: back from Paysera, the page's question reads a payment not yet counted back from Paysera and counts what it
    /// answers paid, without a webhook; at most once in 30 seconds per payment however often it asks.
    /// </summary>
    [Fact]
    public async Task Back_from_Paysera_a_payment_the_webhook_missed_is_read_back_and_counted_once()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign());
            var (member, _) = await host.MemberAsync("Grįžusi Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 45, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var reference = (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            using (var started = await member.PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Reference = reference }))
            {
                started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
            }

            var order = host.Paysera.OrderOf(4500);
            var payment = (await Database.ScalarAsync<string>("SELECT payment_reference FROM identity.pledge_payment WHERE order_id = @o", ("o", order)))!;
            host.Paysera.Paid[order] = 4500;

            // No webhook came: the page's question reads the order back and counts it.
            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.CampaignWithPayment(payment))).PaymentReceived.ShouldBe(true);
            (await PaidAsync(id)).ShouldBe(45);
            (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.CampaignWithPayment(payment))).PaymentReceived.ShouldBe(true);
            (await WebhookAsync(host.CreateClient(), order)).ShouldBe(HttpStatusCode.OK);
            (await PaidAsync(id)).ShouldBe(45, "the webhook after it counts nothing more");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'pledge.paid-online' AND target = @t", ("t", "pledge-campaign:" + id))).ShouldBe(1);

            // A gift not paid yet: read back once, and not again within 30 seconds.
            using (var started = await host.NewBrowser().PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Euros = 12 }))
            {
                started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
            }

            var gift = host.Paysera.OrderOf(1200);
            var giftPayment = (await Database.ScalarAsync<string>("SELECT payment_reference FROM identity.pledge_payment WHERE order_id = @o", ("o", gift)))!;
            using var visitor = host.NewBrowser();
            (await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.CampaignWithPayment(giftPayment))).PaymentReceived.ShouldBe(false);
            host.Paysera.Paid[gift] = 1200;
            (await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.CampaignWithPayment(giftPayment))).PaymentReceived
                .ShouldBe(false, "read back at most once in 30 seconds per payment");
            (await visitor.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Received.ShouldBeNull();
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.1, 8.30.5: a reached campaign's pledges are still paid by their codes once the next campaign is open; the payment
    /// belongs to the campaign of the pledge, and counts there.
    /// </summary>
    [Fact]
    public async Task A_reached_campaigns_pledge_is_paid_by_its_code_while_the_next_campaign_is_open()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            var first = await OpenAsync(admin.Browser, Campaign() with { Goal = 50 });
            var (member, _) = await host.MemberAsync("Ankstesnė Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 80, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var reference = (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(first), new PledgeCloseRequest { Outcome = "reached" })).StatusCode
                .ShouldBe(HttpStatusCode.NoContent);
            var second = await OpenAsync(admin.Browser, Campaign() with { Title = "Antrieji metai" });

            using (var started = await host.NewBrowser().PostAsync(PledgeRoutes.Pay, new PledgePayRequest { Reference = reference }))
            {
                started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
            }

            var order = (await Database.ScalarAsync<string>("SELECT order_id FROM identity.pledge_payment WHERE reference = @r AND campaign_id = @c", ("r", reference), ("c", first)))!;
            order.ShouldNotBeNull("the payment belongs to the reached campaign");
            host.Paysera.Orders[order].Cents.ShouldBe(8000);
            host.Paysera.Paid[order] = 8000;
            (await WebhookAsync(host.CreateClient(), order)).ShouldBe(HttpStatusCode.OK);
            (await PaidAsync(first)).ShouldBe(80);
            (await host.NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).ReceivedTotal.ShouldBe(0L, "nothing counts in the open campaign");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge_payment WHERE campaign_id = @c", ("c", second))).ShouldBe(0);
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }

    /// <summary>
    /// Design 8.30.1: a reached campaign keeps its pledges for the payments, each with its address or account until it is paid in
    /// full (or its last day passed).
    /// </summary>
    [Fact]
    public async Task Closing_reached_keeps_the_address_until_paid_in_full()
    {
        var host = Paysera;
        using var admin = await StaffMembers.ActiveAsync(host, Database, "administrator");
        await NoOpenCampaignAsync();
        try
        {
            var id = await OpenAsync(admin.Browser, Campaign() with { Goal = 50 });
            var (member, email) = await host.MemberAsync("Pasiekusi Narė");
            using var _m = member;
            (await member.PostAsync(PledgeRoutes.Pledge, new PledgeRequest { Amount = 80, Kind = "once" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var reference = (await member.GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign)).Mine!.Reference;
            (await admin.Browser.PostAsync(PledgeRoutes.AdminCloseOf(id), new PledgeCloseRequest { Outcome = "reached" })).StatusCode
                .ShouldBe(HttpStatusCode.NoContent);

            (await Database.ScalarAsync<string>("SELECT payload->>'reference' FROM notify.outbox WHERE kind = 'email.pledge-outcome' AND payload->>'to' = @to", ("to", email)))
                .ShouldBe(reference);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c AND user_id IS NOT NULL AND keep_until IS NOT NULL", ("c", id)))
                .ShouldBe(1, "kept with its account for reminders");

            await PayPledgeAsync(host, member, reference, 3000);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c AND user_id IS NOT NULL", ("c", id))).ShouldBe(1, "paid in part");
            await PayPledgeAsync(host, member, reference, 5000);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.pledge WHERE campaign_id = @c AND email IS NULL AND normalized_email IS NULL AND user_id IS NULL AND keep_until IS NULL", ("c", id)))
                .ShouldBe(1, "paid in full: kept without its address and account");

            var closed = await host.NewBrowser().GetJsonAsync<PledgeCampaignResponse>(PledgeRoutes.Campaign);
            (closed.State, closed.Sum, closed.ReceivedTotal, closed.Outstanding).ShouldBe(("closed", 80L, 80L, 0L));
        }
        finally
        {
            await NoOpenCampaignAsync();
        }
    }
}
