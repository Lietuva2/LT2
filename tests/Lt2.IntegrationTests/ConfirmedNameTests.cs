using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Me;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 6.2, "Confirmed name", over HTTP with the invented provider: who ticks it while confirming their identity gets the provider's
/// name as their display name, marked beside their arguments and comments until they change it, remove the confirmation or the site
/// switches it off; who does not tick it keeps their name and nothing about the name is asked or shown.
/// </summary>
public sealed class ConfirmedNameTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = AppealSteps.SecondBill;
    private const string Setting = "Identity:ConfirmedName";

    private readonly List<IAsyncDisposable> _settings = [];
    private TestBrowser _admin = null!;
    private TestBrowser _moderator = null!;

    private Lt2Factory Host => IdentitySteps.Host(Database);

    public async ValueTask InitializeAsync()
    {
        _admin = (await StaffMembers.SharedAsync(Host, Database, "administrator")).Browser;
        _moderator = (await StaffMembers.SharedAsync(Host, Database, "moderator")).Browser;
        await SetAsync("Identity:Enabled", true);
        await SetAsync("Identity:StartsPerDay", 1000);
        await SetAsync(Setting, true);
    }

    public async ValueTask DisposeAsync()
    {
        for (var i = _settings.Count - 1; i >= 0; i--)
        {
            await _settings[i].DisposeAsync();
        }

        await Database.ExecuteAsync(
            "DELETE FROM identity.person_confirmation; DELETE FROM identity.person_confirmation_attempt; DELETE FROM appeals.confirmed_person; DELETE FROM appeals.confirmed_state;");
        await Database.FreeBillAsync(Bill);
    }

    private async Task SetAsync(string key, object value) => _settings.Add(await _admin.WithSettingAsync(key, value));

    /// <summary>A member with a published argument and a comment under it, both on <see cref="Bill"/>.</summary>
    private async Task<(TestBrowser Member, string Email, Guid Reason)> WriterAsync()
    {
        var (member, email) = await Host.MemberAsync("Rūta M.");
        await Database.PrepareBillAsync(member, _moderator, Bill, "for");
        var reason = (await _moderator.RecordAsync(Bill)).Reasons.Single().Id;
        await member.CommentOkAsync("reason", reason, "Komentaras savo vardu.");
        return (member, email, reason);
    }

    /// <summary>The name and its mark as a visitor reads them: beside the argument, and beside the comment.</summary>
    private async Task<((string? Name, bool Confirmed) Argument, (string? Name, bool Confirmed) Comment)> ShownAsync(Guid reason)
    {
        using var visitor = Host.NewBrowser();
        var argument = (await visitor.RecordAsync(Bill)).Reasons.Single();
        var comment = (await visitor.ThreadAsync("reason", reason)).Items.Single().Author;
        return ((argument.AuthorName, argument.NameConfirmed), (comment.Name, comment.NameConfirmed));
    }

    private async Task<long> AuditsAsync(string email, string action) => await Database.ScalarAsync<long>(
        "SELECT count(*) FROM audit.event WHERE action = @a AND target = @u AND coalesce(details::text, '') NOT ILIKE '%asmuo%'",
        ("a", action), ("u", (await Database.UserIdAsync(email)).ToString()));

    [Fact]
    public async Task A_ticked_name_comes_from_the_provider_with_its_mark_and_a_change_by_hand_takes_the_mark_away()
    {
        var (member, email, reason) = await WriterAsync();
        using var _m = member;
        (await member.MyIdentityAsync()).ShouldSatisfyAllConditions(m => m.NameOffered.ShouldBeTrue(), m => m.NameShown.ShouldBeFalse());
        (await ShownAsync(reason)).ShouldBe((("Rūta M.", false), ("Rūta M.", false)));

        var (confirmed, person) = await member.ConfirmWithNameAsync();

        confirmed.ShouldBe(true);
        var name = "Išgalvotas Asmuo " + person;
        (await ShownAsync(reason)).ShouldBe(((name, true), (name, true)), "earlier texts too: the name is read live");
        (await member.MyIdentityAsync()).NameShown.ShouldBeTrue();
        (await member.GetJsonAsync<MyProfileResponse>(ProfileRoutes.Mine)).NameConfirmed.ShouldBeTrue();
        (await AuditsAsync(email, "profile.display-name-changed")).ShouldBe(1, "that it changed, without the names");
        (await AuditsAsync(email, "profile.name-confirmed")).ShouldBe(1);
        using (var export = JsonDocument.Parse(await member.Client.GetStringAsync(ApiRoutes.Me.Export)))
        {
            export.RootElement.GetProperty("account").GetProperty("displayNameConfirmed").GetBoolean().ShouldBeTrue();
        }

        // The profile's page saved with the name as it is changes nothing of it.
        (await member.SavedFormAsync(f => f with { About = "Mokytoja iš Kauno." })).NameConfirmed.ShouldBeTrue();
        (await member.SavedFormAsync(f => f with { DisplayName = "Rūta Mockutė" })).NameConfirmed.ShouldBeFalse();
        (await ShownAsync(reason)).ShouldBe((("Rūta Mockutė", false), ("Rūta Mockutė", false)));
        (await member.SavedFormAsync(f => f with { DisplayName = name })).NameConfirmed.ShouldBeFalse("typed by hand, also the same name");
        (await member.MyIdentityAsync()).ShouldSatisfyAllConditions(m => m.ConfirmedAt.ShouldNotBeNull("the identity stays confirmed"), m => m.NameShown.ShouldBeFalse());
    }

    [Fact]
    public async Task Without_the_tick_the_name_stays_the_members_own_and_nothing_says_they_confirmed()
    {
        var (member, email, reason) = await WriterAsync();
        using var _m = member;

        (await member.ConfirmWithNameAsync(showName: false)).NameConfirmed.ShouldBeNull();

        (await member.MyIdentityAsync()).ShouldSatisfyAllConditions(m => m.ConfirmedAt.ShouldNotBeNull(), m => m.NameShown.ShouldBeFalse());
        (await ShownAsync(reason)).ShouldBe((("Rūta M.", false), ("Rūta M.", false)));
        (await AuditsAsync(email, "profile.display-name-changed")).ShouldBe(0);
    }

    [Fact]
    public async Task Removing_the_confirmation_leaves_the_name_without_its_mark()
    {
        var (member, _, reason) = await WriterAsync();
        using var _m = member;
        var (_, person) = await member.ConfirmWithNameAsync();

        using (var removed = await member.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine))
        {
            removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await ShownAsync(reason)).Argument.ShouldBe(("Išgalvotas Asmuo " + person, false));
        (await member.ConfirmWithNameAsync(showName: false)).NameConfirmed.ShouldBeNull();
        (await ShownAsync(reason)).Argument.Confirmed.ShouldBeFalse("confirmed again without the tick");
    }

    [Fact]
    public async Task Switched_off_it_is_not_offered_asking_for_it_is_refused_and_no_mark_is_shown()
    {
        var (member, _, reason) = await WriterAsync();
        var (other, _) = await Host.MemberAsync();
        using var _m = member;
        using var _o = other;
        await member.ConfirmWithNameAsync();
        var waiting = await other.StartIdentityAsync(showName: true);
        using var visitor = Host.NewBrowser();
        (await visitor.Client.GetStringAsync("/privatumas")).ShouldContain("id=\"confirmedname\"");
        (await visitor.Client.GetStringAsync("/metodika")).ShouldContain("id=\"confirmed-names\"");

        await using (await _admin.WithSettingAsync(Setting, false))
        {
            (await other.MyIdentityAsync()).ShouldSatisfyAllConditions(m => m.Offered.ShouldBeTrue(), m => m.NameOffered.ShouldBeFalse());
            using (var refused = await other.PostAsync(IdentityRoutes.Start, new IdentityStartRequest { ShowName = true }))
            {
                await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.name-unavailable");
            }

            using (var completed = await other.CompleteIdentityAsync(waiting, IdentitySteps.NextPerson()))
            {
                (await completed.ReadAsync<IdentityCompleteResponse>()).NameConfirmed.ShouldBe(false, "confirmed, and the name dropped");
            }

            (await other.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root)).DisplayName.ShouldBe("Rūta Mockutė");
            (await member.MyIdentityAsync()).NameShown.ShouldBeFalse();
            (await ShownAsync(reason)).ShouldSatisfyAllConditions(s => s.Argument.Confirmed.ShouldBeFalse(), s => s.Comment.Confirmed.ShouldBeFalse());
            (await visitor.Client.GetStringAsync("/privatumas")).ShouldNotContain("id=\"confirmedname\"");
            (await visitor.Client.GetStringAsync("/metodika")).ShouldNotContain("id=\"confirmed-names\"");
        }

        await using (await _admin.WithSettingAsync("Identity:Enabled", false))
        {
            (await ShownAsync(reason)).Argument.Confirmed.ShouldBeFalse("confirming itself is off");
        }

        (await ShownAsync(reason)).Argument.Confirmed.ShouldBeTrue("on again");
    }

    /// <summary>A name is text others read (design 6.2, 8.3): a restricted member confirms their identity, without changing the name.</summary>
    [Fact]
    public async Task A_restricted_member_cannot_take_the_confirmed_name()
    {
        var (member, _, reason) = await WriterAsync();
        using var _m = member;
        var before = await member.StartIdentityAsync(showName: true);
        using (var restricted = await _moderator.PostAsync(
                   AppealRoutes.With(AppealRoutes.RestrictReasonAuthor, reason), new RestrictionRequest { Statement = "Įžeidžiantys argumentai." }))
        {
            restricted.StatusCode.ShouldBe(HttpStatusCode.Created, await restricted.Content.ReadAsStringAsync());
        }

        using (var refused = await member.PostAsync(IdentityRoutes.Start, new IdentityStartRequest { ShowName = true }))
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "writing.restricted");
        }

        using (var completed = await member.CompleteIdentityAsync(before, IdentitySteps.NextPerson()))
        {
            (await completed.ReadAsync<IdentityCompleteResponse>()).NameConfirmed.ShouldBe(false, "restricted while at the provider");
        }

        (await member.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root)).DisplayName.ShouldBe("Rūta M.");
        (await member.MyIdentityAsync()).ConfirmedAt.ShouldNotBeNull();
    }
}
