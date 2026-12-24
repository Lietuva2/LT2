using System.Net;
using System.Net.Http.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.Api.Contracts.Me;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 6.2: while <c>Registration:RequireInvitation</c> is off, nothing asks for an invitation code or says one is needed;
/// a link's code still counts, and one that no longer works stops nobody.
/// </summary>
public sealed class OpenRegistrationTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Setting = "Registration:RequireInvitation";
    private const string Trial = "registruotis galima tik su kvietimo kodu";

    [Fact]
    public async Task The_pages_speak_of_an_invitation_code_only_while_registering_needs_one()
    {
        using var visitor = NewBrowser();
        (await visitor.GetJsonAsync<RegistrationInfoResponse>(ApiRoutes.Auth.Registration)).InvitationRequired.ShouldBeTrue();
        (await PageAsync(visitor, "/")).ShouldContain(Trial);
        (await PageAsync(visitor, "/")).ShouldContain("Turite kvietimo kodą?");
        (await PageAsync(visitor, "/taisykles")).ShouldContain(Trial);
        (await PageAsync(visitor, "/prisijungti")).ShouldContain("Registruokitės su kvietimo kodu.");
        (await PageAsync(visitor, "/prisijungti?registruotis=true")).ShouldContain("id=\"reg-invite\"");

        var admin = (await AdministratorAsync()).Browser;
        await using var open = await admin.WithSettingAsync(Setting, false);

        (await visitor.GetJsonAsync<RegistrationInfoResponse>(ApiRoutes.Auth.Registration)).InvitationRequired.ShouldBeFalse();
        var start = await PageAsync(visitor, "/");
        start.ShouldNotContain("kvietimo kod");
        start.ShouldContain("Neturite paskyros?");
        start.ShouldContain("id=\"home-register\"");
        var terms = await PageAsync(visitor, "/taisykles");
        terms.ShouldNotContain("kvietimo kod");
        terms.ShouldContain("Nekurkite paskyrų kitų žmonių vardu", Case.Sensitive, "the paragraph after the one left out stays");
        (await PageAsync(visitor, "/prisijungti")).ShouldNotContain("kvietimo kod");
        (await PageAsync(visitor, "/prisijungti?registruotis=true")).ShouldNotContain("reg-invite");
    }

    [Fact]
    public async Task Without_a_code_a_person_registers_and_a_links_code_still_counts()
    {
        var admin = (await AdministratorAsync()).Browser;
        await using var open = await admin.WithSettingAsync(Setting, false);
        var code = await CodeAsync(uses: 5);

        using var plain = NewBrowser();
        await RegisterAsync(plain, null);
        using var invited = NewBrowser();
        await RegisterAsync(invited, code);

        (await UsedAsync(code)).ShouldBe(1);
        (await invited.GetJsonAsync<MyInvitationResponse>(ApiRoutes.Me.Invitation)).Needed.ShouldBeFalse();
    }

    [Fact]
    public async Task A_links_code_that_does_not_work_stops_nobody_while_none_is_needed()
    {
        var admin = (await AdministratorAsync()).Browser;
        await using var open = await admin.WithSettingAsync(Setting, false);

        // Unknown from the start.
        using var unknown = NewBrowser();
        await RegisterAsync(unknown, "ZZZZ-ZZZZ");

        // Working at registration, used up by the time the registration is completed.
        var code = await CodeAsync(uses: 1);
        var email = TestData.Email();
        using var late = NewBrowser();
        await SendAsync(late, email, code);
        await Database.ExecuteAsync("UPDATE identity.invitation SET uses_left = 0 WHERE code = @c", ("c", code));
        await late.SignInWithCodeAsync(email);
        await CompleteAsync(late, code);
        (await UsedAsync(code)).ShouldBe(0);
        (await Database.ScalarAsync<string>(
            "SELECT p.invitation_code FROM identity.profile p JOIN identity.\"user\" u ON u.id = p.user_id WHERE u.email = @e", ("e", email)))
            .ShouldBeNull("the account names no code it was not registered with");
    }

    private static async Task RegisterAsync(TestBrowser browser, string? code)
    {
        var email = TestData.Email();
        await SendAsync(browser, email, code);
        await browser.SignInWithCodeAsync(email);
        await CompleteAsync(browser, code);
    }

    private static async Task SendAsync(TestBrowser browser, string email, string? code)
    {
        using var sent = await browser.PostAsync(ApiRoutes.Auth.Register, new RegisterRequest { Email = email, InvitationCode = code });
        sent.StatusCode.ShouldBe(HttpStatusCode.Accepted, await sent.Content.ReadAsStringAsync());
    }

    private static async Task CompleteAsync(TestBrowser browser, string? code)
    {
        using var completed = await browser.SendAsync(
            HttpMethod.Put, ApiRoutes.Me.Registration, new CompleteRegistrationRequest { ConfirmsAdult = true, AcceptsTerms = true, InvitationCode = code });
        completed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await completed.Content.ReadAsStringAsync());
        (await browser.Client.GetFromJsonAsync<MeResponse>(ApiRoutes.Me.Root))!.RegistrationComplete.ShouldBeTrue();
    }

    private async Task<string> CodeAsync(int uses)
    {
        var code = "ATVIRA-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await Database.ExecuteAsync(
            "INSERT INTO identity.invitation (id, code, uses_left, created_at) VALUES (gen_random_uuid(), @c, @u, now())", ("c", code), ("u", uses));
        return code;
    }

    private Task<int> UsedAsync(string code) =>
        Database.ScalarAsync<int>("SELECT used_count FROM identity.invitation WHERE code = @c", ("c", code));

    private static async Task<string> PageAsync(TestBrowser browser, string path) =>
        WebUtility.HtmlDecode(await browser.Client.GetStringAsync(new Uri(path, UriKind.Relative)));
}
