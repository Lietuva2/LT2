using System.Net;
using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Identity;
using Lt2.Identity.Infrastructure;
using Lt2.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 9.5, 6.2, 8.5.4: the session's staff rules and MP link are read from the database once per request, in one
/// statement, and shared by every check in it; <c>GET /me</c> reads the account in one more. A change to the state in the
/// same request makes the next check read again: a write through any Identity context, a transaction's commit, and the
/// session store's own scope (signing in and out).
/// </summary>
public sealed class SessionReadTests(DatabaseFixture database) : ApiTest(database)
{
    /// <summary>The session's row (ticket), the account, the staff and MP state.</summary>
    private const int MemberMeCommands = 3;

    /// <summary>As a member's, and the prepared summary's notice a staff account is shown (design 8.19.2).</summary>
    private const int StaffMeCommands = 4;

    private static bool IsSessionStateRead(string sql) =>
        sql.Contains("identity.politician_link", StringComparison.Ordinal) && sql.Contains("identity.role_activation", StringComparison.Ordinal)
        && sql.Contains("staff_passkey_id", StringComparison.Ordinal);

    private static bool ReadsTheTicket(string sql) => sql.Contains("s.ticket", StringComparison.Ordinal);

    /// <summary>The second of two requests: the first leaves the session's "last seen" fresh, so the count is the request's own.</summary>
    private static async Task<IReadOnlyList<string>> CommandsAsync(CommandCounter counter, TestBrowser browser, string path)
    {
        (await counter.GetAsync(browser.Client, path)).Response.Dispose();
        var (response, commands) = await counter.GetWithCommandsAsync(browser.Client, path);
        using (response)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        }

        return commands;
    }

    [Fact]
    public async Task GET_me_reads_a_members_account_in_three_commands_and_a_moderators_in_four()
    {
        using var counter = new CommandCounter();
        var (member, _) = await Factory.MemberAsync();
        using var _ = member;
        var moderator = await ModeratorAsync();

        var asMember = await CommandsAsync(counter, member, ApiRoutes.Me.Root);
        asMember.Count.ShouldBeLessThanOrEqualTo(MemberMeCommands, string.Join("\n", asMember));
        asMember.Count(IsSessionStateRead).ShouldBe(1, "the staff and MP state are read once, together");
        asMember.Count(ReadsTheTicket).ShouldBe(1, "only the session store reads the ticket");

        var asModerator = await CommandsAsync(counter, moderator.Browser, ApiRoutes.Me.Root);
        asModerator.Count.ShouldBeLessThanOrEqualTo(StaffMeCommands, string.Join("\n", asModerator));
        asModerator.Count(IsSessionStateRead).ShouldBe(1);
        asModerator.Count(ReadsTheTicket).ShouldBe(1);
    }

    /// <summary>Design 8.21: the menu of a signed-in page takes one read more than a visitor's, the state every staff check shares.</summary>
    [Fact]
    public async Task A_members_page_reads_what_its_menu_offers_in_one_statement()
    {
        using var counter = new CommandCounter();
        var (member, _) = await Factory.MemberAsync();
        using var _ = member;

        var commands = await CommandsAsync(counter, member, "/taisykles");
        commands.Count(c => c.Contains("identity.", StringComparison.Ordinal)).ShouldBe(2, "the session store's and the menu's: " + string.Join("\n", commands));
        commands.Count(IsSessionStateRead).ShouldBe(1);
    }

    /// <summary>
    /// A moderator's bill page asks the staff rules from the authorization handler, the moderators' panels and the islands'
    /// server clients, some at the same time: one read serves them all.
    /// </summary>
    [Fact]
    public async Task A_moderators_bill_page_reads_the_staff_state_once()
    {
        using var counter = new CommandCounter();
        var moderator = await ModeratorAsync();

        var commands = await CommandsAsync(counter, moderator.Browser, "/seimas/" + AppealSteps.TaxBill);
        commands.Count(IsSessionStateRead).ShouldBe(1, string.Join("\n", commands));
        commands.Count(ReadsTheTicket).ShouldBe(1);
        var sessionReads = commands.Where(c => c.Contains("identity.session", StringComparison.Ordinal) || c.Contains("identity.role_activation", StringComparison.Ordinal)).ToList();
        sessionReads.Count.ShouldBe(2, "the session store's and the staff and MP state's, nothing more: " + string.Join("\n", sessionReads));
    }

    /// <summary>
    /// The passkey confirmation's path: an <c>ExecuteUpdate</c> on the session outside a transaction. The check before it is
    /// shared, the one after it reads again.
    /// </summary>
    [Fact]
    public async Task A_write_through_an_identity_context_in_the_request_makes_the_next_check_read_again()
    {
        using var staff = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        var (principal, sessionId) = await StaffPrincipalAsync(staff.Email);
        var ct = TestContext.Current.CancellationToken;
        await using var scope = Factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IIdentityModule>();

        (await identity.GetStaffSessionAsync(principal, ct)).RecentlyConfirmed.ShouldBeTrue("signed in with the staff passkey just now");
        var db = scope.ServiceProvider.GetRequiredService<IdentityDb>();
        await db.Sessions.Where(s => s.Id == sessionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.PasskeyConfirmedAt, DateTimeOffset.UtcNow.AddHours(-1)), ct);

        var after = await identity.GetStaffSessionAsync(principal, ct);
        after.RecentlyConfirmed.ShouldBeFalse("the confirmation an hour ago is read, not the one before the write");
        after.ActiveRoles.ShouldBe(["moderator"]);
    }

    /// <summary>
    /// The account's own "end this session" (my sessions) in the request: the staff session and the MP rules see it gone.
    /// </summary>
    [Fact]
    public async Task Ending_the_session_in_the_request_ends_its_staff_session_for_the_next_check()
    {
        using var staff = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        var (principal, sessionId) = await StaffPrincipalAsync(staff.Email);
        var ct = TestContext.Current.CancellationToken;
        await using var scope = Factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IIdentityModule>();

        (await identity.GetStaffSessionAsync(principal, ct)).ActiveRoles.ShouldBe(["moderator"]);
        (await identity.EndSessionAsync(principal, sessionId, ct)).IsSuccess.ShouldBeTrue();

        (await identity.GetStaffSessionAsync(principal, ct)).ActiveRoles.ShouldBeEmpty();
        using var after = await staff.Browser.Client.GetAsync(ApiRoutes.Me.Root);
        after.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, "and the next request is signed out");
    }

    /// <summary>
    /// A check that ran while a write's transaction was open read the state before it; the commit makes the next check read
    /// again (the activation, the lock and the role changes write in transactions).
    /// </summary>
    [Fact]
    public async Task A_check_during_a_writes_transaction_is_not_kept_after_the_commit()
    {
        using var staff = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        var (principal, _) = await StaffPrincipalAsync(staff.Email);
        var userId = await Database.UserIdAsync(staff.Email);
        var ct = TestContext.Current.CancellationToken;
        await using var scope = Factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IIdentityModule>();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDb>();

        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            // As a reset does: the staff passkey goes, so no staff role works.
            await db.Profiles.Where(p => p.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(p => p.StaffPasskeyId, (byte[]?)null), ct);
            (await identity.GetStaffSessionAsync(principal, ct)).ActiveRoles.ShouldBe(["moderator"], "read on another context: not committed yet");
            await transaction.CommitAsync(ct);
        }

        (await identity.GetStaffSessionAsync(principal, ct)).ActiveRoles.ShouldBeEmpty();
    }

    /// <summary>
    /// Signing out writes through the session store's own scope; the request's checks after it read again (and so after a
    /// sign-in, whose new row the store adds the same way).
    /// </summary>
    [Fact]
    public async Task Signing_out_through_the_session_store_makes_the_requests_next_check_read_again()
    {
        using var staff = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        var (principal, sessionId) = await StaffPrincipalAsync(staff.Email);
        var ct = TestContext.Current.CancellationToken;
        await using var scope = Factory.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = principal };
        try
        {
            var identity = scope.ServiceProvider.GetRequiredService<IIdentityModule>();
            (await identity.GetStaffSessionAsync(principal, ct)).ActiveRoles.ShouldBe(["moderator"]);

            await scope.ServiceProvider.GetRequiredService<SessionTicketStore>().RemoveAsync(sessionId.ToString(), ct);

            (await identity.GetStaffSessionAsync(principal, ct)).ActiveRoles.ShouldBeEmpty();
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    /// <summary>The staff member's principal as its passkey session's request carries it: the account and the session key.</summary>
    private async Task<(ClaimsPrincipal Principal, Guid SessionId)> StaffPrincipalAsync(string email)
    {
        var userId = await Database.UserIdAsync(email);
        var sessionId = await Database.ScalarAsync<Guid>(
            "SELECT id FROM identity.session WHERE user_id = @u AND passkey_id IS NOT NULL ORDER BY created_at DESC LIMIT 1", ("u", userId));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(SessionTicketStore.SessionIdClaim, sessionId.ToString())], "test"));
        return (principal, sessionId);
    }
}
