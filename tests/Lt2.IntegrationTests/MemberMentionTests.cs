using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Me;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.36 over HTTP: an argument or a comment may mention members with a public profile. Those who wrote on the bill are offered at
/// once, anyone else only by name; who may not be mentioned is neither found nor shown, whatever was written before.
/// </summary>
public sealed class MemberMentionTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9861";

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        await Database.ExecuteAsync("INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @bill, 'Bandomoji pataisa su minimais dalyviais')", ("bill", Bill));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await CleanAsync();

    private async Task CleanAsync()
    {
        await Database.FreeBillAsync(Bill);
        await Database.DeleteBillsAsync(Bill);
    }

    private static Task<HttpResponseMessage> ReasonAsync(TestBrowser author, string text, params string[] members) =>
        author.PostAsync(AppealRoutes.ReasonsOf(Bill), new ReasonRequest { Side = "for", Text = text, ProfileIds = members });

    private static async Task<Guid> ReasonOkAsync(TestBrowser author, string text, params string[] members)
    {
        using var written = await ReasonAsync(author, text, members);
        written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
        return (await written.ReadAsync<ReasonCreatedResponse>()).Id;
    }

    private static async Task<Guid> CommentOkAsync(TestBrowser author, Guid reason, string text, params string[] members)
    {
        using var written = await author.PostAsync(CommentRoutes.ThreadOf("reason", reason), new CommentRequest { Text = text, ProfileIds = members });
        written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
        return (await written.ReadAsync<CommentCreatedResponse>()).Id;
    }

    private static async Task<IReadOnlyList<BillPersonResponse>> PeopleAsync(TestBrowser browser, string? words = null) =>
        (await browser.GetJsonAsync<BillPeopleResponse>(AppealRoutes.PeopleOf(Bill, words))).Items;

    private static async Task<string> NewsAsync(TestBrowser browser) =>
        WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/veikla", TestContext.Current.CancellationToken));

    [Fact]
    public async Task Those_who_wrote_on_the_bill_are_offered_at_once_and_others_only_by_name()
    {
        var (mockute, _, mockuteId) = await Factory.PublicMemberAsync("Živilė Mockutė-Šarkė", "Mokytoja iš Kauno.\n" + "Rašau apie švietimą ir kultūrą, dalyvauju kaimynų bendruomenėje.");
        var (writer, _, writerId) = await Factory.PublicMemberAsync("Rašantis Dalyvis", about: null);
        var (commenter, _, commenterId) = await Factory.PublicMemberAsync("Komentuojanti Dalyvė", about: null);
        var (plain, _) = await Factory.MemberAsync("Živilė Be Profilio");
        using var _1 = mockute;
        using var _2 = writer;
        using var _3 = commenter;
        using var _4 = plain;

        (await PeopleAsync(plain)).ShouldBeEmpty();
        var reason = await ReasonOkAsync(writer, "Argumentas, po kuriuo kalbama.");
        await CommentOkAsync(commenter, reason, "Pritariu šiam argumentui.");
        await CommentOkAsync(plain, reason, "Ir aš pritariu, be profilio.");
        (await PeopleAsync(plain)).Select(p => p.ProfileId).ShouldBe([commenterId, writerId], "the latest first; who has no public profile is not offered");
        (await PeopleAsync(writer)).Select(p => p.ProfileId).ShouldBe([commenterId], "never oneself");

        // By name: the beginnings of its words, without the letters' marks.
        var found = (await PeopleAsync(plain, "zivil sark")).ShouldHaveSingleItem();
        (found.ProfileId, found.Name).ShouldBe((mockuteId, "Živilė Mockutė-Šarkė"));
        found.About.ShouldNotBeNull().ShouldBe("Mokytoja iš Kauno. Rašau apie švietimą ir kultūrą, dalyvauju…");
        (await PeopleAsync(plain, "Mockutė")).Select(p => p.ProfileId).ShouldContain(mockuteId);
        (await PeopleAsync(mockute, "zivil sark")).ShouldBeEmpty("never oneself");
        foreach (var nobody in new[] { "zi sa", "ivil", "živilė be", "%%%", "___", "ži%" })
        {
            (await PeopleAsync(plain, nobody)).Select(p => p.ProfileId).ShouldNotContain(mockuteId, nobody);
        }

        using var visitor = NewBrowser();
        (await visitor.Client.GetAsync(AppealRoutes.PeopleOf(Bill, "zivile"))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var answer = await plain.Client.GetAsync(AppealRoutes.PeopleOf(Bill, "zivile"));
        answer.Headers.CacheControl!.NoStore.ShouldBeTrue();
        (await answer.Content.ReadAsStringAsync()).ShouldNotContain("userId", Case.Insensitive);
    }

    [Fact]
    public async Task A_text_mentions_members_who_see_it_in_their_news_until_they_leave()
    {
        var (mentioned, _, id) = await Factory.PublicMemberAsync("Minima Dalyvė");
        var (author, _) = await Factory.MemberAsync("Autorius Minintis");
        using var _1 = mentioned;
        using var _2 = author;
        using var visitor = NewBrowser();
        var reason = await ReasonOkAsync(author, "Minima Dalyvė tai jau aiškino.", id, id);
        var comment = await CommentOkAsync(author, reason, "Ką manote?", id);

        async Task<IReadOnlyList<MentionedMemberResponse>> ShownAsync() => (await visitor.AllReasonsAsync(Bill)).Single(r => r.Id == reason).Members;
        (await ShownAsync()).ShouldBe([new MentionedMemberResponse(id, "Minima Dalyvė")], "once");
        (await visitor.ThreadAsync("reason", reason)).Items.ShouldHaveSingleItem().Members.ShouldHaveSingleItem().ProfileId.ShouldBe(id);
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/{Bill}"))
            .ShouldContain($"id=\"reason-about-{reason}-people\">Paminėta: <a href=\"{ProfileRoutes.Page(id, "Minima Dalyvė")}\">Minima Dalyvė</a>");

        var news = await NewsAsync(mentioned);
        news.ShouldContain($"news-mentioned-{reason:N}");
        news.ShouldContain($"news-mentioned-{comment:N}");
        news.ShouldContain("Jus paminėjo");
        (await NewsAsync(author)).ShouldNotContain("news-mentioned-");
        using (var export = JsonDocument.Parse(await author.Client.GetStringAsync(ApiRoutes.Me.Export)))
        {
            export.RootElement.GetProperty("appeals").GetProperty("comments").EnumerateArray().ShouldHaveSingleItem()
                .GetProperty("members").EnumerateArray().Select(m => m.GetString()).ShouldBe([id]);
        }

        // "Leisti mane paminėti" unticked: shown nowhere, offered to nobody; ticked again, the same mentions stand.
        (await mentioned.SavedFormAsync(f => f with { Mentions = false })).ShouldSatisfyAllConditions(s => s.Mentions.ShouldBeFalse(), s => s.ProfileId.ShouldBe(id));
        (await mentioned.MyProfileAsync()).Mentions.ShouldBeFalse();
        (await ShownAsync()).ShouldBeEmpty();
        (await NewsAsync(mentioned)).ShouldNotContain("news-mentioned-");
        (await PeopleAsync(author, "minima dalyve")).Select(p => p.ProfileId).ShouldNotContain(id);
        await (await ReasonAsync(author, "Dar kartą apie tą pačią dalyvę.", id)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "member-mention.not-found");
        (await mentioned.SavedFormAsync(f => f with { Mentions = true })).Mentions.ShouldBeTrue();
        (await ShownAsync()).ShouldHaveSingleItem();

        // Under an earlier consent, which said nothing of mentions, nobody is mentioned until the text in force is accepted.
        await Database.ExecuteAsync(
            "UPDATE identity.consent SET text_version = '2026-12-30' WHERE kind = 'public-profile' AND user_id = (SELECT user_id FROM identity.profile WHERE public_profile_id = @id)", ("id", id));
        (await ShownAsync()).ShouldBeEmpty();
        (await PeopleAsync(author, "minima dalyve")).Select(p => p.ProfileId).ShouldNotContain(id);
        (await mentioned.SendAsync(HttpMethod.Put, ProfileRoutes.MineConsent, new ProfileConsentRequest { TextVersion = ProfileLimits.ConsentVersion })).IsSuccessStatusCode.ShouldBeTrue();
        (await ShownAsync()).ShouldHaveSingleItem();

        // The profile off: its id is retired, so a profile switched on again is not the one mentioned.
        await mentioned.SavedProfileAsync(null, isPublic: false);
        (await ShownAsync()).ShouldBeEmpty();
        (await mentioned.SavedProfileAsync(null, isPublic: true)).ProfileId.ShouldNotBe(id);
        (await ShownAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Five_people_at_most_and_never_oneself()
    {
        var (author, _, own) = await Factory.PublicMemberAsync("Autorė Su Profiliu");
        var (other, _, id) = await Factory.PublicMemberAsync("Kita Dalyvė");
        using var _1 = author;
        using var _2 = other;
        await (await ReasonAsync(author, "Argumentas apie save pačią.", own)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "member-mention.not-found");
        await (await ReasonAsync(author, "Argumentas apie nesamą žmogų.", ProfileSteps.UnknownProfileId())).ShouldBeProblemAsync(HttpStatusCode.NotFound, "member-mention.not-found");

        var mps = new List<string>();
        foreach (var mp in new[] { MpSteps.Uosyte, MpSteps.Klevinskas, MpSteps.Berzinyte, MpSteps.Liepaitis, MpSteps.Gluosnis })
        {
            mps.Add((await Database.SlugAsync(mp))!);
        }

        Task<HttpResponseMessage> WithAsync(int count) =>
            author.PostAsync(AppealRoutes.ReasonsOf(Bill), new ReasonRequest { Side = "for", Text = "Argumentas apie kelis žmones.", MpSlugs = mps.Take(count).ToList(), ProfileIds = [id] });
        await (await WithAsync(5)).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "validation");
        using var written = await WithAsync(4);
        written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());

        // An edit takes the mention back.
        var reason = (await written.ReadAsync<ReasonCreatedResponse>()).Id;
        (await author.SendAsync(HttpMethod.Put, AppealRoutes.ReasonOf(reason), new ReasonRequest { Side = "for", Text = "Argumentas be paminėjimų." })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await author.AllReasonsAsync(Bill)).Single(r => r.Id == reason).Members.ShouldBeEmpty();
    }
}
