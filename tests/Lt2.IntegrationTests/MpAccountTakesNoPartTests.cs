using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Organisations;
using Lt2.IntegrationTests.Infrastructure;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.5.4 (decided by the owner, 2026-11-17): the MP's own account takes no part, so the forms are not shown to it. The
/// islands learn it from the caller's own answers read in the browser: <c>GET /me</c> names the MP and the part (<c>mp</c> or
/// <c>office</c>), and <c>GET /me/bills</c> says <c>mpAccount</c> for the front page's rows. An office member and every other
/// member get false. The MP's own account represents no organisation: the take-over ends its roles (owner, 2026-12-14).
/// </summary>
public sealed class MpAccountTakesNoPartTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Bill = AppealSteps.TaxBill;

    [Fact]
    public async Task The_callers_own_answers_say_an_mps_own_account_and_nobody_else()
    {
        using var mp = await Factory.MpAccountAsync(MpSteps.Ievaite);
        var (office, officeKey, _) = await Factory.OfficeMemberAsync(mp, "Biuro Narys Atsakymams");
        var (member, _) = await Factory.MemberAsync("Paprastas Narys");
        using var _o = office;
        using var _k = officeKey;
        using var _m = member;
        try
        {
            (await MyBillsAsync(mp.Browser)).MpAccount.ShouldBeTrue();
            (await mp.Browser.MeAsync()).Mp.ShouldNotBeNull().Part.ShouldBe("mp");

            (await MyBillsAsync(office)).MpAccount.ShouldBeFalse("an office member takes part in their own name");
            (await office.MeAsync()).Mp.ShouldNotBeNull().Part.ShouldBe("office");

            (await MyBillsAsync(member)).MpAccount.ShouldBeFalse();
            (await member.MeAsync()).Mp.ShouldBeNull();

            // The server refuses as before (the safety net), whatever the forms show.
            await (await mp.Browser.TakeSideAsync(Bill, "for")).ShouldBeProblemAsync(HttpStatusCode.Forbidden, "mp.takes-no-part");
        }
        finally
        {
            await office.DeleteAccountAsync();
            await member.DeleteAccountAsync();
            await mp.Browser.DeleteAccountAsync();
            await Database.FreeBillAsync(Bill);
        }
    }

    /// <summary>
    /// Design 8.5.4 (owner, 2026-12-14): the MP's own account represents no organisation, so the take-over is refused while the
    /// account is an organisation's only representative, with nothing linked, no passkey and the link still unused; once the
    /// organisation is closed (or has another representative) the same link takes the profile over.
    /// </summary>
    [Fact]
    public async Task The_takeover_is_refused_while_the_account_is_an_organisations_only_representative()
    {
        using var mp = await Factory.OfficialMemberAsync(MpSteps.Klevinskas);
        var slug = (await Database.SlugAsync(MpSteps.Klevinskas))!;
        using var authenticator = new SoftwareAuthenticator();
        try
        {
            var organisation = await mp.RegisterOrganisationAsync(OrganisationSteps.NewName("Seimo nario organizacija"));
            (await mp.ClaimAsync(slug)).Dispose();
            var token = await Database.TakeoverTokenAsync(MpSteps.Klevinskas.Address);
            using (var refused = await mp.TakeOverAsync(authenticator, token))
            {
                await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "mp.only-representative");
            }

            (await Database.OpenLinksAsync(MpSteps.Klevinskas.SeimasPersonId, "mp")).ShouldBe(0);
            (await mp.MeAsync()).PasskeyCount.ShouldBe(0);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM identity.politician_token WHERE token_hash = sha256(convert_to(@t, 'UTF8')) AND used_at IS NULL", ("t", token)))
                .ShouldBe(1, "the refused request used nothing up");
            (await mp.GetJsonAsync<OrganisationManagementResponse>(OrganisationRoutes.ManagementOf(organisation.Slug))).IsRepresentative.ShouldBeTrue();

            // Closed, the organisation needs no representative: the same link takes the profile over.
            using (var closed = await mp.PostAsync(OrganisationRoutes.CloseOf(organisation.Slug), new { }))
            {
                closed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await closed.Content.ReadAsStringAsync());
            }

            using (var taken = await mp.TakeOverAsync(authenticator, token))
            {
                taken.StatusCode.ShouldBe(HttpStatusCode.OK, await taken.Content.ReadAsStringAsync());
            }

            (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM appeals.organisation_representative WHERE organisation_id = @o AND ended_at IS NULL", ("o", organisation.Id))).ShouldBe(0);
        }
        finally
        {
            await mp.DeleteAccountAsync();
        }
    }

    /// <summary>
    /// Design 8.5.4 (owner, 2026-12-14): with another representative, the take-over ends the account's role and deletes its unused
    /// links; the other representative stays. The server's refusal stays as the safety net: an MP's own account that still held a
    /// role could neither act for the organisation nor comment in its name (<c>mp.takes-no-part</c>).
    /// </summary>
    [Fact]
    public async Task The_takeover_ends_the_accounts_representative_roles_and_the_mps_account_never_acts_for_an_organisation()
    {
        const string StatementBill = AppealSteps.ThirdBill;
        using var mp = await Factory.OfficialMemberAsync(MpSteps.Liepaitis);
        var slug = (await Database.SlugAsync(MpSteps.Liepaitis))!;
        var (colleague, _) = await Factory.MemberAsync("Tomas Atstovas");
        using var _c = colleague;
        using var authenticator = new SoftwareAuthenticator();
        try
        {
            var name = OrganisationSteps.NewName("Bendra organizacija");
            var organisation = await mp.RegisterOrganisationAsync(name);
            var used = await mp.PostJsonAsync<InviteCreatedResponse>(OrganisationRoutes.InvitesOf(organisation.Slug), new { });
            var unused = await mp.PostJsonAsync<InviteCreatedResponse>(OrganisationRoutes.InvitesOf(organisation.Slug), new { });
            using (var accepted = await colleague.PostAsync(OrganisationRoutes.AcceptInvite, new InviteTokenRequest { Token = used.Token }))
            {
                accepted.StatusCode.ShouldBe(HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync());
            }

            (await mp.ClaimAsync(slug)).Dispose();
            using (var taken = await mp.TakeOverAsync(authenticator, await Database.TakeoverTokenAsync(MpSteps.Liepaitis.Address)))
            {
                taken.StatusCode.ShouldBe(HttpStatusCode.OK, await taken.Content.ReadAsStringAsync());
            }

            (await mp.GetJsonAsync<OrganisationManagementResponse>(OrganisationRoutes.ManagementOf(organisation.Slug))).IsRepresentative.ShouldBeFalse();
            (await colleague.GetJsonAsync<OrganisationManagementResponse>(OrganisationRoutes.ManagementOf(organisation.Slug))).Representatives
                .ShouldHaveSingleItem().DisplayName.ShouldBe("Tomas Atstovas");
            var userId = await Database.UserIdAsync(MpSteps.Liepaitis.Address);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.organisation_invite WHERE created_by_user_id = @u AND used_at IS NULL", ("u", userId))).ShouldBe(0, "its unused link went");
            var (stranger, _) = await Factory.MemberAsync();
            using (stranger)
            {
                await (await stranger.PostAsync(OrganisationRoutes.AcceptInvite, new InviteTokenRequest { Token = unused.Token }))
                    .ShouldBeProblemAsync(HttpStatusCode.NotFound, "invite.not-found");
                await stranger.DeleteAccountAsync();
            }

            // The safety net: a role the MP's own account still held acts for nothing.
            await Database.FreeBillAsync(StatementBill);
            var statement = await colleague.PublishStatementAsync(StatementBill, organisation.Slug, "for", "Organizacija pritaria pataisai.");
            await Database.ExecuteAsync(
                "INSERT INTO appeals.organisation_representative (id, organisation_id, user_id, granted_at) VALUES (gen_random_uuid(), @o, @u, now())",
                ("o", organisation.Id), ("u", userId));
            using (var changed = await mp.SendAsync(HttpMethod.Put, OrganisationRoutes.Of(organisation.Slug), new OrganisationRequest { Name = name, Description = "Seimo nario aprašymas." }))
            {
                await changed.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "mp.takes-no-part");
            }

            await (await mp.PostAsync(OrganisationRoutes.InvitesOf(organisation.Slug), new { })).ShouldBeProblemAsync(HttpStatusCode.Forbidden, "mp.takes-no-part");
            await (await mp.CommentAsync("statement", statement.Id, "Seimo nario komentaras organizacijos vardu."))
                .ShouldBeProblemAsync(HttpStatusCode.Forbidden, "mp.takes-no-part");
            using (var left = await mp.PostAsync(OrganisationRoutes.LeaveOf(organisation.Slug), new { }))
            {
                left.StatusCode.ShouldBe(HttpStatusCode.NoContent, "leaving stays open to it");
            }
        }
        finally
        {
            await colleague.DeleteAccountAsync();
            await mp.DeleteAccountAsync();
            await Database.FreeBillAsync(StatementBill);
        }
    }

    /// <summary>
    /// The take-over and an accepted invitation change one account one at a time: an invitation accepted while the account is being
    /// taken over waits for it and is then refused, so no role outlives the take-over that ended them. The take-over is held open
    /// here as the service makes it: the person's lock taken, the MP's link written and not yet committed.
    /// </summary>
    [Fact]
    public async Task An_invitation_accepted_while_the_profile_is_being_taken_over_waits_and_is_refused()
    {
        var (representative, _) = await Factory.MemberAsync("Laura Atstovė");
        var (invited, email) = await Factory.MemberAsync("Rasa Pakviestoji");
        using var _r = representative;
        using var _i = invited;
        try
        {
            var organisation = await representative.RegisterOrganisationAsync(OrganisationSteps.NewName("Kviečianti organizacija"));
            var invite = await representative.PostJsonAsync<InviteCreatedResponse>(OrganisationRoutes.InvitesOf(organisation.Slug), new { });
            var userId = await Database.UserIdAsync(email);
            var key = "lt2.participation:" + userId.ToString("N");

            Task<HttpResponseMessage> accepting;
            await using (var connection = new NpgsqlConnection(Database.AdminConnectionString))
            {
                await connection.OpenAsync();
                await using var takeover = await connection.BeginTransactionAsync();
                await using (var command = new NpgsqlCommand(
                    """
                    SELECT pg_advisory_xact_lock(hashtextextended(@k, 0));
                    INSERT INTO identity.politician_link (id, user_id, seimas_person_id, part, verified_by, created_at)
                    VALUES (gen_random_uuid(), @u, 98009999, 'mp', 'takeover-link', now());
                    """,
                    connection,
                    takeover))
                {
                    command.Parameters.AddWithValue("k", key);
                    command.Parameters.AddWithValue("u", userId);
                    await command.ExecuteNonQueryAsync();
                }

                accepting = invited.PostAsync(OrganisationRoutes.AcceptInvite, new InviteTokenRequest { Token = invite.Token });
                for (var waited = 0; waited < 100 && !accepting.IsCompleted; waited++)
                {
                    if (await Database.ScalarAsync<long>(
                        "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND ((classid::bigint << 32) | objid::bigint) = hashtextextended(@k, 0)",
                        ("k", key)) > 0)
                    {
                        break;
                    }

                    await Task.Delay(100);
                }

                await takeover.CommitAsync();
            }

            await (await accepting).ShouldBeProblemAsync(HttpStatusCode.Forbidden, "mp.takes-no-part");
            (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM appeals.organisation_representative WHERE user_id = @u AND ended_at IS NULL", ("u", userId))).ShouldBe(0);
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM identity.politician_link WHERE seimas_person_id = 98009999");
            await invited.DeleteAccountAsync();
            await representative.DeleteAccountAsync();
        }
    }

    private static Task<MyBillsResponse> MyBillsAsync(TestBrowser browser) =>
        browser.GetJsonAsync<MyBillsResponse>($"{ApiRoutes.Me.Bills}?numbers={Uri.EscapeDataString(Bill)}");
}
