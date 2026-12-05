using Lt2.Api.Contracts.Analytics;
using Lt2.Web.Client.Analytics;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.26.1 item 2 (owner, 2026-11-18): the list of closed bills on <c>/statistika</c>, its state in the address with
/// fallbacks, what it asks the API for, and where "Rodyti daugiau" leads; and how the API reads the same filters.
/// </summary>
public sealed class AnalyticsListTests
{
    private static AnalyticsListState Read(
        string? yearText = null, string? accounts = null, string? from = null, string? to = null, string? q = null,
        string? result = null, string? majority = null, string? sort = null, string? show = null) =>
        AnalyticsList.Read(yearText, accounts, from, to, q, result, majority, sort, show);

    [Fact]
    public void The_plain_address_is_every_closed_bill_of_the_term_newest_first_ten_at_a_time()
    {
        var plain = Read();
        plain.ShouldBe(new AnalyticsListState(null, false, null, null, null, "", "", "", 10));
        plain.Filtered.ShouldBeFalse();
        AnalyticsList.Address(plain).ShouldBe("/statistika");
        AnalyticsList.Query(plain).ShouldBe(new AnalyticsBillQuery(Limit: 10));
    }

    [Fact]
    public void The_lithuanian_words_of_the_address_become_the_apis_values()
    {
        var state = Read(yearText: "2026", accounts: "senesnes", from: "2026-03-01", to: "2026-10-31", q: " pajamų ", result: "skyresi", majority: "nera", sort: "skirtumas", show: "30");
        AnalyticsList.Query(state).ShouldBe(new AnalyticsBillQuery(
            new DateOnly(2026, 3, 1), new DateOnly(2026, 10, 31), "pajamų", AnalyticsBillQuery.Differed, "none", AnalyticsBillQuery.Difference, 30));
        AnalyticsList.Address(state).ShouldBe(
            "/statistika?metai=2026&paskyros=senesnes&nuo=2026-03-01&iki=2026-10-31&q=pajam%C5%B3&rezultatas=skyresi&dauguma=nera&rikiuoti=skirtumas&rodyti=30");
        state.Filtered.ShouldBeTrue();
    }

    [Fact]
    public void A_value_the_page_would_not_make_is_the_default()
    {
        var state = Read(result: "x", majority: "taip", sort: "abc", show: "5", accounts: "visos");
        state.ShouldBe(new AnalyticsListState(null, false, null, null, null, "", "", "", 10));
        Read(show: "301").Shown.ShouldBe(10);
        Read(q: new string('a', 101)).Query.ShouldBeNull();
    }

    [Fact]
    public void A_typed_day_that_is_not_a_date_is_kept_for_its_field_but_not_used()
    {
        var state = Read(from: "2026-13-01", to: "vakar");
        (state.FromInvalid, state.ToInvalid, state.From).ShouldBe((true, true, "2026-13-01"));
        AnalyticsList.Query(state).From.ShouldBeNull();
        AnalyticsList.Address(state).ShouldBe("/statistika", "the next address forgets it");
    }

    [Fact]
    public void Days_the_wrong_way_round_are_not_used_and_the_page_says_so()
    {
        var state = Read(from: "2026-10-31", to: "2026-03-01");
        state.Reversed.ShouldBeTrue();
        (AnalyticsList.Query(state).From, AnalyticsList.Query(state).To).ShouldBe((null, null));
    }

    [Fact]
    public void Rodyti_daugiau_adds_fifty_without_a_fragment()
    {
        AnalyticsList.More(Read(q: "XVP"), found: 25).ShouldBe("/statistika?q=XVP&rodyti=60");
        AnalyticsList.More(Read(show: "30"), found: 25).ShouldBeNull("every bill found is shown");
        AnalyticsList.More(Read(show: "300"), found: 400).ShouldBeNull("the list holds as many as it may");
        AnalyticsList.More(Read(show: "260"), found: 400)!.ShouldBe("/statistika?rodyti=300", "the last press before the cap adds fewer");
    }

    [Fact]
    public void Filtrai_counts_the_fields_under_it_and_not_the_search_or_the_order()
    {
        Read().Active.ShouldBe(0);
        Read(yearText: "2026", accounts: "senesnes", show: "30").Active.ShouldBe(0, "the period, the accounts and the length are not the list's filters");
        Read(q: "pajamų", sort: "skirtumas").Active.ShouldBe(0, "the search and the order stand outside \"Filtrai\" (owner, 2026-12-05)");
        Read(q: "pajamų").Filtered.ShouldBeTrue("\"Išvalyti\" clears the search too");
        Read(sort: "skirtumas").Filtered.ShouldBeTrue();
        Read(from: "vakar").Active.ShouldBe(1, "a day that is not a date is set too, so its field and error show");
        Read(from: "2026-03-01", to: "2026-10-31", q: "x", result: "sutapo", majority: "uz", sort: "pozicijos").Active.ShouldBe(4);
    }

    [Fact]
    public void Isvalyti_keeps_the_period_and_the_accounts_and_clears_the_list()
    {
        var state = Read(yearText: "2026", accounts: "senesnes", q: "pajamų", result: "sutapo", show: "30");
        AnalyticsList.Cleared(state).ShouldBe("/statistika?metai=2026&paskyros=senesnes");
    }

    [Fact]
    public void The_api_reads_the_same_filters_and_falls_back_to_its_defaults()
    {
        AnalyticsBillQuery.Read("2026-03-01", "2026-10-31", " pajamų ", "agreed", "against", "positions", "40")
            .ShouldBe(new AnalyticsBillQuery(new DateOnly(2026, 3, 1), new DateOnly(2026, 10, 31), "pajamų", "agreed", "against", "positions", 40));
        AnalyticsBillQuery.Read("2026-02-30", null, "", "x", "for ", "x", "0").ShouldBe(new AnalyticsBillQuery());
        AnalyticsBillQuery.Read(null, null, null, null, null, null, "5000").Limit.ShouldBe(AnalyticsBillQuery.MaxLimit);
        AnalyticsBillQuery.Read("2026-10-31", "2026-03-01", null, null, null, null, null).ShouldBe(new AnalyticsBillQuery(), "a range that ends before it starts");
    }

    [Fact]
    public void A_query_the_server_passes_is_read_as_the_api_reads_its_parameters()
    {
        new AnalyticsBillQuery(new DateOnly(2026, 10, 31), new DateOnly(2026, 3, 1), " pajamų ", "x", "for ", "x", 0).Normalised()
            .ShouldBe(new AnalyticsBillQuery(Search: "pajamų"));
        new AnalyticsBillQuery(Limit: 5000).Normalised().Limit.ShouldBe(AnalyticsBillQuery.MaxLimit);
        var asked = new AnalyticsBillQuery(new DateOnly(2026, 3, 1), new DateOnly(2026, 10, 31), "pajamų", "agreed", "against", "positions", 40);
        asked.Normalised().ShouldBe(asked);
    }

    [Fact]
    public void The_apis_address_leaves_the_defaults_out() =>
        AnalyticsRoutes.Of(2026, true, new AnalyticsBillQuery(Search: "XVP-0412", Sort: AnalyticsBillQuery.Difference, Limit: 31))
            .ShouldBe("/api/v1/analytics?year=2026&accounts=older&q=XVP-0412&sort=difference&limit=31");
}
