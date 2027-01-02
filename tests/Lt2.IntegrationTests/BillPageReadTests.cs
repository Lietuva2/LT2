using System.Net;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Web.Services;
using Microsoft.AspNetCore.Http;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 9.5: a bill's page reads the bill's record, its catalogue entry, its final vote, its decision without one and its planned date
/// once per request, however many of the page's parts, islands and modules ask for them (the Appeals module's
/// <c>RecordsOfRequest</c>, the web host's <c>CatalogueOfRequest</c> and <c>AgendaOfRequest</c>), and its whole count of
/// database commands stays where it was measured, so a new caller that reads again shows here.
/// </summary>
public sealed class BillPageReadTests(DatabaseFixture database) : ApiTest(database)
{
    /// <summary>
    /// A visitor's page of a bill with an argument, a statement and a comment under each (55 before the reads were shared, 39
    /// before the statements' counts used the record already read; one more for the bill's main committee, design 8.32.4, one
    /// for the bills considered together, 8.12.1, and one for its proposals, of which it has none, 7.2; whether there are speeches'
    /// summaries, 8.29.5, comes with its votes). Two are its main committee's day and conclusion, read only for a bill that has
    /// one, as most do since past sittings' agendas are read (8.32.2): the tests give it one.
    /// </summary>
    private const int VisitorPageCommands = 43;

    /// <summary>The same page for the argument's author: as a visitor's, the session and the member's own (91 before).</summary>
    private const int MemberPageCommands = 68;

    /// <summary>The reads each asked for once: the record, the catalogue entry, the final vote, the decision without one, the planned date.</summary>
    private static readonly (string Name, Func<string, bool> Is)[] SharedReads =
    [
        ("the bill's record", sql => sql.Contains("FROM appeals.bill_record AS b", StringComparison.Ordinal) && sql.Contains("b.bill_number = @number", StringComparison.Ordinal)),
        ("the catalogue entry", sql => sql.Contains("FROM parliament.bill AS b", StringComparison.Ordinal) && sql.Contains("SELECT b.number, b.title", StringComparison.Ordinal)),
        ("the final vote", sql => sql.Contains(".stage = 'Adoption'", StringComparison.Ordinal) && sql.Contains("INNER JOIN parliament.vote AS ", StringComparison.Ordinal)
            && !sql.Contains("parliament.bill_outcome", StringComparison.Ordinal)),
        ("the decision without a final vote", sql => sql.Contains("komiteto siūlymo atmesti", StringComparison.Ordinal)),
        ("the planned date", sql => sql.Contains("FROM parliament.planned_item", StringComparison.Ordinal)),
    ];

    /// <summary>The second of two requests, so the count is the page's own (the first warms the session; setting reads are not counted).</summary>
    private static async Task<IReadOnlyList<string>> CommandsAsync(CommandCounter counter, TestBrowser browser, string path)
    {
        (await counter.GetAsync(browser.Client, path)).Response.Dispose();
        var (response, commands) = await counter.GetWithCommandsAsync(browser.Client, path);
        using (response)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        }

        return commands.Where(s => !SettingRead(s) && !PledgeRead(s)).ToList();
    }

    /// <summary>
    /// A runtime setting's read is left out: the settings are cached for the process (<c>SettingsReader.CacheDuration</c>) and
    /// the cache is emptied when any test sets one, so whether the second request reads one depends on what ran beside it.
    /// </summary>
    private static bool SettingRead(string sql) => sql.Contains("FROM config.setting AS s", StringComparison.Ordinal);

    /// <summary>
    /// The pledge line's read (design 8.30.3) is left out too: the campaign is kept a few seconds for the process
    /// (<c>PledgeCampaignMemo</c>) and every pledge write clears it, so whether the second request reads it depends on the time
    /// and on the pledge tests that ran beside it (CI, 2026-12-05: 40 commands, the extra one the campaign's read).
    /// </summary>
    private static bool PledgeRead(string sql) => sql.Contains("FROM identity.pledge", StringComparison.Ordinal);

    /// <summary>The bill has a main committee, whatever the tests before left: the seeded one, or any.</summary>
    private Task GiveMainCommitteeAsync() => Database.ExecuteAsync(
        "UPDATE parliament.bill SET lead_committee_id = (SELECT id FROM parliament.body WHERE slug = 'biudzeto-ir-finansu-komitetas') WHERE number = @number AND lead_committee_id IS NULL",
        ("number", AppealSteps.TaxBill));

    private static void ShouldReadOnceEach(IReadOnlyList<string> commands, int bound)
    {
        var all = string.Join("\n----\n", commands);
        foreach (var (name, isRead) in SharedReads)
        {
            commands.Count(isRead).ShouldBe(1, $"{name} is read once in the request:\n{all}");
        }

        commands.Count.ShouldBeLessThanOrEqualTo(bound, all);
    }

    [Fact]
    public async Task A_bills_page_reads_its_record_and_catalogue_entry_once_and_no_more_commands_than_measured()
    {
        using var counter = new CommandCounter();
        var moderator = await ModeratorAsync();
        var bill = await Factory.PrepareCommentedBillAsync(Database, moderator.Browser, AppealSteps.TaxBill);
        await GiveMainCommitteeAsync();
        await bill.ArgumentAuthor.CommentOkAsync("reason", bill.ReasonId, "Ar tai tikrai paliestų šeimos verslą?");
        await bill.ArgumentAuthor.CommentOkAsync("statement", bill.StatementId, "Kokias šeimas asociacija turi omenyje?");
        var path = "/seimas/" + AppealSteps.TaxBill;

        using var visitor = NewBrowser();
        ShouldReadOnceEach(await CommandsAsync(counter, visitor, path), VisitorPageCommands);
        ShouldReadOnceEach(await CommandsAsync(counter, bill.ArgumentAuthor, path), MemberPageCommands);
    }

    /// <summary>
    /// The link previews take only the record's description (design 8.13.1): a vote's page and the vote's and the bill's preview
    /// images read neither the sides' counts nor the arguments, and run no more commands than measured (17, 17 and 15 when they
    /// read the whole record). An old version's address still makes the preview, to redirect to the current one.
    /// </summary>
    [Fact]
    public async Task The_previews_read_the_records_description_without_its_counts_or_arguments()
    {
        using var counter = new CommandCounter();
        var moderator = await ModeratorAsync();
        await Factory.PrepareCommentedBillAsync(Database, moderator.Browser, AppealSteps.TaxBill);
        await GiveMainCommitteeAsync();
        using var visitor = NewBrowser();
        foreach (var (path, bound) in new[]
                 {
                     ($"/seimas/balsavimai/{ReasonsToComeSteps.TaxConsiderationVote}", 7),
                     ($"/img/votes/{ReasonsToComeSteps.TaxConsiderationVote}/0000000000000000.png", 7),
                     ($"/img/bills/{AppealSteps.TaxBill}/0000000000000000.png", 10), // with the bills considered together (8.12.1) and the main committee's day and conclusion
                 })
        {
            (await counter.GetAsync(visitor.Client, path)).Response.Dispose();
            var (response, commands) = await counter.GetWithCommandsAsync(visitor.Client, path);
            using (response)
            {
                response.StatusCode.ShouldBe(path.StartsWith("/img/", StringComparison.Ordinal) ? HttpStatusCode.Redirect : HttpStatusCode.OK, path);
            }

            var counted = commands.Where(s => !SettingRead(s) && !PledgeRead(s)).ToList();
            var all = string.Join("\n----\n", counted);
            counted.ShouldNotContain(
                s => s.Contains("FROM appeals.position", StringComparison.Ordinal) || s.Contains("FROM appeals.reason", StringComparison.Ordinal), $"{path}:\n{all}");
            counted.Count.ShouldBeLessThanOrEqualTo(bound, $"{path}:\n{all}");
        }
    }

    private static HttpContextAccessor Request(string method) =>
        new HttpContextAccessor { HttpContext = new DefaultHttpContext { Request = { Method = method } } };

    [Fact]
    public async Task A_GET_reads_each_key_once_whether_one_or_many_are_asked_for()
    {
        var reads = new KeyedReads<string>(Request("GET"));
        var asked = new List<string>();
        Task<string?> One(string key, CancellationToken _)
        {
            asked.Add(key);
            return Task.FromResult<string?>(key == "XVP-0412" ? "found" : null);
        }

        Task<IReadOnlyDictionary<string, string>> Many(List<string> keys, CancellationToken _)
        {
            asked.AddRange(keys);
            return Task.FromResult<IReadOnlyDictionary<string, string>>(keys.Where(k => k != "XVP-9999").ToDictionary(k => k, k => "found"));
        }

        (await reads.OneAsync("XVP-0412", One, CancellationToken.None)).ShouldBe("found");
        (await reads.OneAsync("XVP-0412", One, CancellationToken.None)).ShouldBe("found");
        (await reads.OneAsync("XVP-0001", One, CancellationToken.None)).ShouldBeNull();
        (await reads.ManyAsync(["XVP-0412", "XVP-0001", "XVP-0533", "XVP-9999"], Many, CancellationToken.None))
            .Keys.ShouldBe(["XVP-0412", "XVP-0533"], ignoreOrder: true, "a key without a value is kept as missing, not read again");
        (await reads.OneAsync("XVP-0533", One, CancellationToken.None)).ShouldBe("found");
        asked.ShouldBe(["XVP-0412", "XVP-0001", "XVP-0533", "XVP-9999"]);
    }

    [Fact]
    public async Task Any_other_request_reads_afresh_and_a_failed_read_is_read_again()
    {
        var calls = 0;
        Task<string?> Read(string key, CancellationToken _)
        {
            calls++;
            return Task.FromResult<string?>(key);
        }

        var write = new KeyedReads<string>(Request("POST"));
        write.Shares.ShouldBeFalse();
        await write.OneAsync("XVP-0412", Read, CancellationToken.None);
        await write.OneAsync("XVP-0412", Read, CancellationToken.None);
        calls.ShouldBe(2, "a write's request never shares a read");

        var page = new KeyedReads<string>(Request("GET"));
        await Should.ThrowAsync<InvalidOperationException>(() => page.OneAsync("XVP-0412", (_, _) => Task.FromException<string?>(new InvalidOperationException()), CancellationToken.None));
        (await page.OneAsync("XVP-0412", Read, CancellationToken.None)).ShouldBe("XVP-0412");
        calls.ShouldBe(3);
    }
}
