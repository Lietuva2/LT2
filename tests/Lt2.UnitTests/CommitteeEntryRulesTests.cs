using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>Design 8.32.2 and 8.32.3: which committee days, conclusion days, addresses and results staff may send.</summary>
public sealed class CommitteeEntryRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    [Theory]
    [InlineData(-7, true)]
    [InlineData(-8, false)]
    [InlineData(31, true)]
    [InlineData(32, false)]
    public void A_committee_day_is_from_7_days_back_to_31_days_ahead(int offset, bool accepted) =>
        CommitteeEntryRules.DayAccepted(Today.AddDays(offset), Today).ShouldBe(accepted);

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(-365, true)]
    [InlineData(-366, false)]
    public void A_conclusion_is_not_after_today_and_at_most_a_year_back(int offset, bool accepted) =>
        CommitteeEntryRules.ConclusionDayAccepted(Today.AddDays(offset), Today).ShouldBe(accepted);

    [Theory]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/abc", true)]
    [InlineData(" https://E-SEIMAS.lrs.lt/portal/legalAct/lt/TAK/abc ", true)]
    [InlineData("https://www.lrs.lt/sip/portal.show?p_r=35763", false)]
    [InlineData("http://e-seimas.lrs.lt/portal/legalAct/lt/TAK/abc", false)]
    [InlineData("", false)]
    public void A_conclusion_is_on_e_seimas(string address, bool accepted) =>
        (CommitteeEntryRules.ConclusionSource(address) is not null).ShouldBe(accepted);

    [Theory]
    [InlineData(true, null, null, null, true)]
    [InlineData(true, 5, 0, 0, false)]
    [InlineData(false, 7, 0, 2, true)]
    [InlineData(false, 0, 0, 0, true)]
    [InlineData(false, 30, 30, 30, true)]
    [InlineData(false, 31, 0, 0, false)]
    [InlineData(false, -1, 0, 0, false)]
    [InlineData(false, 7, null, 2, false)]
    public void The_result_is_consensus_or_three_numbers_from_0_to_30(bool consensus, int? votesFor, int? against, int? abstain, bool accepted) =>
        CommitteeEntryRules.ResultAccepted(consensus, votesFor, against, abstain).ShouldBe(accepted);
}
