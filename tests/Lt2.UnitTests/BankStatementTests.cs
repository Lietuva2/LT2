using Lt2.Api.Contracts.Pledges;

namespace Lt2.UnitTests;

/// <summary>Design 8.29.1: a bank statement read in the administrators' browser, its incoming payments matched by payment code.</summary>
public sealed class BankStatementTests
{
    private const string Header =
        "﻿\"SĄSKAITOS  (LT000000000000000000) IŠRAŠAS (UŽ LAIKOTARPĮ: 2026-10-26-2026-12-01)\";\r\n"
        + "\"DOK NR.\";\"DATA\";\"VALIUTA\";\"SUMA\";\"MOKĖTOJO ARBA GAVĖJO PAVADINIMAS\";\"MOKĖTOJO ARBA GAVĖJO IDENTIFIKACINIS KODAS\";\"SĄSKAITA\";"
        + "\"KREDITO ĮSTAIGOS PAVADINIMAS\";\"KREDITO ĮSTAIGOS SWIFT KODAS\";\"MOKĖJIMO PASKIRTIS\";\"TRANSAKCIJOS KODAS\";\"DOKUMENTO DATA\";"
        + "\"TRANSAKCIJOS TIPAS\";\"NUORODA\";\"DEBETAS/KREDITAS\";\"SUMA SĄSKAITOS VALIUTA\";\"SĄSKAITOS NR\";\"SĄSKAITOS VALIUTA\";\r\n";

    private static string Line(string doc, string amount, string purpose, string transaction, string side, string currency = "EUR", string note = "") =>
        $"\"{doc}\";2026-10-26;\"{currency}\";{amount};\"Vardenis Pavardenis\";\"\";\"LT000000000000000001\";\"\";\"\";\"{purpose}\";\"{transaction}\";2026-10-25;"
        + $"\"PMNTRCDTESCT\";\"{note}\";\"{side}\";{amount};\"LT000000000000000000\";\"EUR\";\r\n";

    [Fact]
    public void Only_incoming_euro_payments_are_read_with_the_code_found_in_their_purpose()
    {
        var reading = BankStatement.Read(Header
            + Line("CLR1", "21,91", "kortelė; UAB Pavyzdys", "RO1", "D")
            + Line("CLR2", "25,00", "Parama LT2-7KQ4", "RO2", "C")
            + Line("CLR3", "1 200,50", "parama lt2 8mnp ačiū", "RO3", "C")
            + Line("CLR4", "10,00", "Parama", "RO4", "C")
            + Line("CLR5", "10,00", "LT2-7KQ4", "RO5", "C", currency: "USD")
            + Line("CLR6", "15,00", "Parama", "RO6", "C", note: "LT2-ABCD"));

        reading.Refusal.ShouldBeNull();
        reading.Lines.Select(l => (l.Cents, l.Reference, l.Date)).ShouldBe(
        [
            (2500L, "LT2-7KQ4", "2026-10-26"),
            (120050L, "LT2-8MNP", "2026-10-26"),
            (1000L, (string?)null, "2026-10-26"),
            (1500L, "LT2-ABCD", "2026-10-26"),
        ]);
    }

    [Fact]
    public void A_line_keeps_the_same_key_when_the_statement_is_read_again_and_no_payer_detail()
    {
        var text = Header + Line("CLR2", "25,00", "Parama LT2-7KQ4", "RO2", "C") + Line("CLR3", "25,00", "Parama LT2-7KQ4", "", "C");
        var first = BankStatement.Read(text).Lines;
        var again = BankStatement.Read(text).Lines;

        first.Select(l => l.Key).ShouldBe(again.Select(l => l.Key));
        first.Select(l => l.Key).Distinct().Count().ShouldBe(2);
        first[0].Key.ShouldMatch("^[0-9a-f]{64}$");
        first[0].ToString().ShouldNotContain("Pavardenis");
    }

    [Fact]
    public void A_file_that_is_not_a_statement_is_refused()
    {
        BankStatement.Read("a;b;c\r\n1;2;3").Refusal.ShouldBe("pledge.statement");
        BankStatement.Read("").Refusal.ShouldBe("pledge.statement");
        BankStatement.Read(Header).ShouldSatisfyAllConditions(r => r.Refusal.ShouldBeNull(), r => r.Lines.ShouldBeEmpty());
    }

    [Theory]
    [InlineData("21,91", 2191L)]
    [InlineData("1 234,56", 123456L)]
    [InlineData("1234.5", 123450L)]
    [InlineData("1,234.56", 123456L)]
    [InlineData("25", 2500L)]
    [InlineData("-3,00", -300L)]
    [InlineData("", null)]
    [InlineData("abc", null)]
    public void A_sum_is_read_with_a_comma_or_a_point_before_the_cents(string written, long? cents) =>
        BankStatement.Cents(written).ShouldBe(cents);

    [Fact]
    public void A_payment_counts_in_whole_euros_rounded_half_up()
    {
        BankStatement.Euros(2550).ShouldBe(26);
        BankStatement.Euros(2549).ShouldBe(25);
        BankStatement.Euros(2500).ShouldBe(25);
    }

    [Theory]
    [InlineData("Parama LT2-7KQ4", "LT2-7KQ4")]
    [InlineData("lt2 7kq4 ačiū", "LT2-7KQ4")]
    [InlineData("LT27KQ4", "LT2-7KQ4")]
    [InlineData("Sąskaita LT207044000491", null)]
    [InlineData("LT2-7KQ45", null)]
    [InlineData("XLT2-7KQ4", null)]
    [InlineData("7KQ4", null)]
    [InlineData(null, null)]
    public void A_payment_code_is_found_in_a_purpose_only_with_its_prefix_and_standing_alone(string? purpose, string? code) =>
        PledgeReferences.Find(purpose).ShouldBe(code);
}
