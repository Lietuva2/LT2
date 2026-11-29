using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Responses never reveal whether an address is registered (design 6.2), and neither does the time they take: the answers to a
/// code request, a wrong code and a registration run the same database statements whether or not the address has an account.
/// What is compared is the work (the SQL of every command the request ran), not the clock.
/// </summary>
public sealed class UnknownAddressWorkTests(DatabaseFixture database) : ApiTest(database)
{
    [Fact]
    public async Task A_code_request_runs_the_same_statements_for_an_unknown_address_and_writes_only_the_code_and_its_email_for_a_member()
    {
        using var commands = new CommandCounter();
        var member = TestData.Email("narys");
        using (var own = NewBrowser())
        {
            await own.RegisterAndSignInAsync(member);
        }

        using var browser = NewBrowser();
        await WarmAsync(browser);
        var (known, knownSql) = await commands.PostWithCommandsAsync(browser, ApiRoutes.Auth.Code, new RequestCodeRequest { Email = member });
        var (unknown, unknownSql) = await commands.PostWithCommandsAsync(
            browser, ApiRoutes.Auth.Code, new RequestCodeRequest { Email = TestData.Email("nera") });

        known.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        unknown.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var written = knownSql.Except(unknownSql).Where(s => !Savepoint(s) && !SettingRead(s)).ToList();
        written.Select(Inserted).ShouldBe(["identity.sign_in_code", "notify.outbox"], Show(knownSql, unknownSql));
        knownSql.Where(s => !written.Contains(s) && !Savepoint(s) && !SettingRead(s))
            .ShouldBe(unknownSql.Where(s => !SettingRead(s)), Show(knownSql, unknownSql));
        unknownSql.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task A_wrong_code_runs_the_same_statements_for_a_registered_address_with_a_code_an_unknown_one_and_a_locked_account()
    {
        using var commands = new CommandCounter();
        var member = TestData.Email("narys");
        using (var own = NewBrowser())
        {
            await own.RegisterAsync(member);
        }

        var locked = TestData.Email("uzrakinta");
        using (var own = NewBrowser())
        {
            await own.RegisterAndSignInAsync(locked);
            using var again = await own.PostAsync(ApiRoutes.Auth.Code, new RequestCodeRequest { Email = locked });
            again.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        await Database.ExecuteAsync(
            "UPDATE identity.profile SET locked_at = now() WHERE user_id = (SELECT id FROM identity.\"user\" WHERE email = @e)", ("e", locked));

        using var browser = NewBrowser();
        await WarmAsync(browser);
        var answers = new List<(HttpResponseMessage Response, IReadOnlyList<string> Sql)>();
        foreach (var email in new[] { member, TestData.Email("nera"), locked })
        {
            answers.Add(await commands.PostWithCommandsAsync(browser, ApiRoutes.Auth.SignIn, new SignInRequest { Email = email, Code = "000000" }));
        }

        foreach (var (response, _) in answers)
        {
            await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "auth.code-invalid");
        }

        answers[0].Sql.ShouldNotBeEmpty();
        answers[1].Sql.Where(s => !SettingRead(s)).ShouldBe(answers[0].Sql.Where(s => !SettingRead(s)), Show(answers[0].Sql, answers[1].Sql));
        answers[2].Sql.Where(s => !SettingRead(s)).ShouldBe(answers[0].Sql.Where(s => !SettingRead(s)), Show(answers[0].Sql, answers[2].Sql));
        (await Database.ScalarAsync<int>(
            """
            SELECT max(c.failed_attempts) FROM identity.sign_in_code c JOIN identity."user" u ON u.id = c.user_id
            WHERE u.email = @e AND c.consumed_at IS NULL
            """,
            ("e", member))).ShouldBe(1, "the registered address's code counted the wrong guess");
        (await Database.ScalarAsync<int>(
            """
            SELECT max(c.failed_attempts) FROM identity.sign_in_code c JOIN identity."user" u ON u.id = c.user_id
            WHERE u.email = @e AND c.consumed_at IS NULL
            """,
            ("e", locked))).ShouldBe(0, "a locked account's code is not spent by a guess (design 8.3)");
    }

    [Fact]
    public async Task Registering_a_members_address_runs_the_statements_of_a_new_addresss_registration_but_the_accounts_creation()
    {
        using var commands = new CommandCounter();
        var member = TestData.Email("narys");
        using (var own = NewBrowser())
        {
            await own.RegisterAndSignInAsync(member);
        }

        using var browser = NewBrowser();
        await WarmAsync(browser);
        var (known, knownSql) = await commands.PostWithCommandsAsync(
            browser, ApiRoutes.Auth.Register, new RegisterRequest { Email = member, InvitationCode = TestData.Invitation });
        var (fresh, freshSql) = await commands.PostWithCommandsAsync(
            browser, ApiRoutes.Auth.Register, new RegisterRequest { Email = TestData.Email("nauja"), InvitationCode = TestData.Invitation });

        known.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        fresh.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        // A new address's account is created (its user row, after Identity's look-up of the generated user name, and its profile);
        // a member's address loads its account by id instead. Everything else is the same statements in the same order.
        bool Account(string sql) => Savepoint(sql) || sql.Contains("FROM identity.\"user\"", StringComparison.Ordinal)
            || Inserted(sql) is "identity.user" or "identity.profile";
        freshSql.Where(s => Inserted(s) is not null && !Savepoint(s)).Select(Inserted)
            .ShouldBe(["identity.bot_check_use", "identity.user", "identity.profile", "identity.sign_in_code", "notify.outbox"]);
        knownSql.Count(s => s.Contains("FROM identity.\"user\"", StringComparison.Ordinal)).ShouldBe(1);
        knownSql.Where(s => !Account(s) && !SettingRead(s)).ShouldBe(freshSql.Where(s => !Account(s) && !SettingRead(s)), Show(knownSql, freshSql));
        (await Factory.OutboxCountAsync(member)).ShouldBe(2, "the member's address got its code as before");
    }

    /// <summary>A request of each kind first, so caches filled by the first request of a process do not differ between the two compared.</summary>
    private static async Task WarmAsync(TestBrowser browser)
    {
        using var code = await browser.PostAsync(ApiRoutes.Auth.Code, new RequestCodeRequest { Email = TestData.Email("nera") });
        using var signIn = await browser.PostAsync(ApiRoutes.Auth.SignIn, new SignInRequest { Email = TestData.Email("nera"), Code = "000000" });
    }

    private static bool Savepoint(string sql) => sql.TrimStart().StartsWith("SAVEPOINT", StringComparison.Ordinal)
        || sql.TrimStart().StartsWith("RELEASE SAVEPOINT", StringComparison.Ordinal);

    /// <summary>
    /// A runtime setting's read: the settings are cached for the process (<c>SettingsReader.CacheDuration</c>) and the cache
    /// is emptied when any test sets one, so whether a request reads one depends on what ran before it, not on the address.
    /// </summary>
    private static bool SettingRead(string sql) => sql.Contains("FROM config.setting AS s", StringComparison.Ordinal);

    /// <summary>The table an INSERT writes to, without quotes, or null for another statement.</summary>
    private static string? Inserted(string sql) => sql.TrimStart().StartsWith("INSERT INTO ", StringComparison.Ordinal)
        ? sql.TrimStart().Split(' ', StringSplitOptions.RemoveEmptyEntries)[2].Replace("\"", "", StringComparison.Ordinal)
        : null;

    private static string Show(IReadOnlyList<string> first, IReadOnlyList<string> second) =>
        "first:\n" + string.Join("\n---\n", first) + "\n\nsecond:\n" + string.Join("\n---\n", second);
}
