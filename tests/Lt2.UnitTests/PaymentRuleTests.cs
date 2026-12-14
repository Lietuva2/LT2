using System.Text;
using Lt2.Identity.Application.Pledges;
using Lt2.Identity.Domain;

namespace Lt2.UnitTests;

/// <summary>Design 8.30.5: paying a pledge through Paysera.</summary>
public sealed class PaymentRuleTests
{
    [Theory]
    [InlineData(50, "once", 1, 0, 50)]
    [InlineData(50, "once", 1, 20, 30)]
    [InlineData(50, "once", 1, 50, 0)]
    [InlineData(50, "once", 1, 80, 0)]
    [InlineData(10, "monthly", 12, 0, 10)]
    [InlineData(10, "monthly", 12, 115, 5)]
    [InlineData(10, "monthly", 12, 120, 0)]
    public void The_button_asks_a_one_time_pledge_for_what_is_left_and_a_monthly_one_for_a_month_or_what_is_left(int amount, string kind, int months, int paid, int expected) =>
        PaymentRules.PayNow(amount, kind, months, paid).ShouldBe(expected);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(10_000, true)]
    [InlineData(10_001, false)]
    public void Support_without_a_pledge_is_1_to_10000_euros(int euros, bool allowed) => PaymentRules.IsGift(euros).ShouldBe(allowed);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-100, 0)]
    [InlineData(49, 0)]
    [InlineData(50, 1)]
    [InlineData(2500, 25)]
    [InlineData(2549, 25)]
    [InlineData(2550, 26)]
    public void Cents_count_as_whole_euros_half_up(long cents, int euros) => PaymentRules.Euros(cents).ShouldBe(euros);

    [Fact]
    public void Euros_go_to_Paysera_as_cents() => PaymentRules.Cents(25).ShouldBe(2500);

    [Fact]
    public void The_webhook_counts_only_with_the_client_secrets_HMAC_SHA256_of_the_raw_body_in_hex()
    {
        var body = Encoding.UTF8.GetBytes("""{"event":{"type":"order","name":"amount_paid_updated"},"order":{"id":"o-1"}}""");
        var signature = PaymentRules.Sign(body, "slaptas");
        signature.ShouldMatch("^[0-9a-f]{64}$");

        PaymentRules.SignatureMatches(body, "slaptas", signature).ShouldBeTrue();
        PaymentRules.SignatureMatches(body, "slaptas", signature.ToUpperInvariant()).ShouldBeTrue("hex in either case");
        PaymentRules.SignatureMatches(body, "kitas", signature).ShouldBeFalse();
        PaymentRules.SignatureMatches(Encoding.UTF8.GetBytes("{}"), "slaptas", signature).ShouldBeFalse();
        PaymentRules.SignatureMatches(body, "slaptas", null).ShouldBeFalse();
        PaymentRules.SignatureMatches(body, "slaptas", "ne-hex").ShouldBeFalse();
        PaymentRules.SignatureMatches(body, null, signature).ShouldBeFalse("without a configured secret nothing matches");
        PaymentRules.SignatureMatches(body, "", PaymentRules.Sign(body, "x")).ShouldBeFalse();
    }

    [Fact]
    public void A_payment_reference_is_random_and_carries_no_pledge_code()
    {
        var one = PaymentRules.NewReference();
        one.ShouldMatch("^LT2P-[0-9a-f]{20}$");
        PaymentRules.NewReference().ShouldNotBe(one);
    }

    [Fact]
    public void The_webhook_names_its_orders_by_id_order_id_and_reference_at_any_depth()
    {
        var (ids, references) = PledgeHandlers.Named(Encoding.UTF8.GetBytes(
            """{"event":{"id":"e-1"},"order":{"id":"o-1","reference":"LT2P-ab","purchase":{"reference":"LT2P-cd"}},"payment":{"order_id":"o-2","amount":5}}"""));
        ids.ShouldBe(["e-1", "o-1", "o-2"], ignoreOrder: true);
        references.ShouldBe(["LT2P-ab", "LT2P-cd"], ignoreOrder: true);
        // Paysera's own envelope (payment status_updated): the order under paysera_order_id, our reference under merchant_order_id.
        var paysera = PledgeHandlers.Named(Encoding.UTF8.GetBytes(
            """{"version":"1","event":{"type":"payment","name":"status_updated"},"order":{"paysera_order_id":"01a24850-0000","merchant_order_id":"LT2P-ef"},"payment":{"id":"01a24851-0000","status":"completed","amount":2000,"currency":"EUR","method":"bank"},"timestamp":1}"""));
        paysera.Ids.ShouldContain("01a24850-0000");
        paysera.References.ShouldBe(["LT2P-ef"]);
        var none = PledgeHandlers.Named(Encoding.UTF8.GetBytes("ne json"));
        none.Ids.ShouldBeEmpty();
        none.References.ShouldBeEmpty();
    }

    [Fact]
    public void Back_from_Paysera_a_payment_is_read_back_at_most_once_in_30_seconds()
    {
        var gate = new PaymentReadBacks();
        var start = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
        gate.MayReadBack("LT2P-a", start).ShouldBeTrue();
        gate.MayReadBack("LT2P-a", start.AddSeconds(29)).ShouldBeFalse();
        gate.MayReadBack("LT2P-b", start.AddSeconds(29)).ShouldBeTrue("each payment on its own");
        gate.MayReadBack("LT2P-a", start.AddSeconds(30)).ShouldBeTrue();
        gate.MayReadBack("LT2P-a", start.AddSeconds(31)).ShouldBeFalse();
    }
}
