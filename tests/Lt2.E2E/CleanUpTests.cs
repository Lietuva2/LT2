using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// What the other classes rely on to leave the shared stack as they found it and to read their own mail (agents/testing.md):
/// a setting whose change was saved although the answer never came is put back; the follow job's records go with the
/// test's texts, whoever else is followed; a new email is found in a full mailbox, which drops its oldest.
/// </summary>
public sealed class CleanUpTests(AdministratorFixture administrator) : E2ETest, IClassFixture<AdministratorFixture>
{
    [E2ETheory]
    [InlineData("Registration:RequireInvitation", "ne")]
    [InlineData("Identity:RepresentativesFrom", "2026-01-01")]
    public async Task A_setting_saved_without_its_answer_arriving_is_put_back(string key, string typed)
    {
        var stored = await StoredAsync(key);
        var admin = await administrator.PageAsync();
        var reached = 0;
        await admin.RouteAsync("**/api/v1/admin/settings/**", async route =>
        {
            // The server saves it, and its answer is lost.
            reached = (await route.FetchAsync()).Status;
            await route.AbortAsync();
        }, new() { Times = 1 });
        string? meanwhile = null;
        admin.RequestFailed += Failed;
        try
        {
            (await Record.ExceptionAsync(() => administrator.ChangeSettingAsync(key, typed))).ShouldBeOfType<ShouldAssertException>("the screen said it failed");
        }
        finally
        {
            admin.RequestFailed -= Failed;
        }

        reached.ShouldBe(200, "the server saved the change");
        meanwhile.ShouldNotBeNull("the page never got the answer");
        (await StoredAsync(key)).ShouldBe(stored, "the value and whether it has a row are as before");

        // What the next tests do first: a registration with an invitation, and an organisation.
        await using var member = await PasskeyBrowser.StartAsync("native");
        await PasskeyTests.RegisterAsync(member.Page, "Kita Narė");
        await IdentityTests.RegisterOrganisationAsync(member.Page);

        void Failed(object? sender, IRequest request) => meanwhile = request.Url;
    }

    [E2ETheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_follow_jobs_record_of_a_tests_text_goes_and_anyone_elses_stays(bool someoneElseIsFollowed)
    {
        await using var member = await PasskeyBrowser.StartAsync("native");
        var email = await PasskeyTests.RegisterAsync(member.Page, "Rašanti Narė");
        var (written, body) = await E2ESteps.ApiAsync(member.Page, "POST", "/api/v1/bills/XVP-0618/record/reasons",
            new { side = "for", text = "Argumentas, apie kurį praneštų sekantiems (E2E bandymas)." });
        written.ShouldBe(201, body);
        var own = (await E2ESteps.SqlAsync($"select r.id from appeals.reason r join identity.\"user\" u on u.id = r.author_user_id where lower(u.email) = '{email}'")).Trim();
        var (elses, follower) = (Guid.NewGuid(), Guid.NewGuid());
        var started = DateTimeOffset.UtcNow.AddSeconds(-1);
        try
        {
            await E2ESteps.SqlAsync(
                $"""
                insert into notify.bill_event (bill_number, kind, key, first_seen, outcome)
                values ('XVP-0618', 'member', '{own}', now(), 'sent'), ('XVP-0618', 'member', '{elses}', now(), 'sent')
                on conflict do nothing;
                """);
            if (someoneElseIsFollowed)
            {
                await E2ESteps.SqlAsync($"insert into notify.follow (user_id, kind, key, created_at) values ('{follower}', 'member', 'e2e-{follower:N}', now())");
            }

            var (_, texts) = await E2EData.ForgetAsync($"'{email}'");
            texts.ShouldBe([Guid.Parse(own)]);
            await E2EData.ForgetMemberEventsAsync(texts);
            await E2EData.ForgetSinceAsync(started);
            (await E2ESteps.SqlAsync($"select key from notify.bill_event where kind = 'member' and key in ('{own}', '{elses}')")).Trim()
                .ShouldBe(elses.ToString());
        }
        finally
        {
            await E2ESteps.SqlAsync($"delete from notify.bill_event where kind = 'member' and key = '{elses}'; delete from notify.follow where user_id = '{follower}'");
        }
    }

    [E2EFact]
    public async Task A_new_email_is_found_when_the_mailbox_dropped_an_old_one_meanwhile()
    {
        var to = E2ESteps.NewEmail("dezute");
        var query = $"to:\"{to}\" subject:\"Bandomasis laiškas\"";
        try
        {
            var oldest = await SendAsync(to, "pirmas");
            var kept = await SendAsync(to, "antras");
            var before = await Mailpit.IdsAsync(query);
            before.ShouldBe([oldest, kept], ignoreOrder: true);

            using (var http = new HttpClient { BaseAddress = new Uri(Mailpit.Url) })
            {
                using var drop = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/messages") { Content = JsonContent.Create(new { IDs = new[] { oldest } }) };
                (await http.SendAsync(drop)).EnsureSuccessStatusCode();
            }

            var sent = await SendAsync(to, "trečias");
            var found = await Mailpit.NewAsync(query, before);
            found.Id.ShouldBe(sent);
            found.Text.ShouldContain("trečias");
            (await Mailpit.IdsAsync(query)).Count.ShouldBe(before.Count, "as many as before, and one of them new");
            await SendAsync(to, "trečias");
            (await Mailpit.IdsAsync(query)).Except(before).Count().ShouldBe(2, "a second delivery is seen");
        }
        finally
        {
            await Mailpit.DeleteToAsync(to);
        }
    }

    /// <summary>The setting's row, or nothing when it was never changed.</summary>
    private static async Task<string> StoredAsync(string key) =>
        (await E2ESteps.SqlAsync($"select value::text from config.setting where key = '{key}'")).Trim();

    /// <summary>An email straight into Mailpit; returns its id.</summary>
    private static async Task<string> SendAsync(string to, string text)
    {
        using var http = new HttpClient { BaseAddress = new Uri(Mailpit.Url) };
        using var answer = await http.PostAsJsonAsync("/api/v1/send", new
        {
            From = new { Email = "bandymas@pavyzdys.test" },
            To = new[] { new { Email = to } },
            Subject = "Bandomasis laiškas",
            Text = text,
        });
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ID").GetString()!;
    }
}
