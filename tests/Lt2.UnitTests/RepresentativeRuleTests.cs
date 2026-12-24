using System.Text.Json;
using Lt2.Identity.Domain;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>Design 6.2, "Speaking for an organisation": when the requirement holds, what it refuses, whose passkeys it locks, and the settings that hold only together.</summary>
public sealed class RepresentativeRuleTests
{
    [Theory]
    [InlineData(true, "2027-02-01", "2027-01-31", false)]
    [InlineData(true, "2027-02-01", "2027-02-01", true)]
    [InlineData(true, "off", "2027-02-01", false)]
    [InlineData(false, "2027-02-01", "2027-02-01", false)]
    public void The_requirement_holds_from_its_day_while_confirming_is_on(bool enabled, string from, string today, bool holds) =>
        RepresentativeRules.InForce(enabled, from, DateOnly.ParseExact(today, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(holds);

    [Theory]
    [InlineData(false, false, false, null)]
    [InlineData(true, false, false, "representative.identity-required")]
    [InlineData(true, false, true, "representative.identity-required")]
    [InlineData(true, true, false, "representative.passkey-required")]
    [InlineData(true, true, true, null)]
    public void The_identity_is_asked_first_and_then_the_passkey(bool inForce, bool confirmed, bool passkeySession, string? refusal) =>
        RepresentativeRules.Refusal(inForce, confirmed, passkeySession).ShouldBe(refusal);

    [Theory]
    [InlineData(true, true, true, false, false, "Locked")]
    [InlineData(true, true, true, false, true, "Replaces")]
    [InlineData(true, true, true, true, false, "Free")]
    [InlineData(true, true, false, false, false, "Free")]
    [InlineData(true, false, true, false, false, "Free")]
    [InlineData(false, true, true, false, false, "Free")]
    public void Only_a_representatives_passkeys_are_locked_outside_a_passkey_session(bool inForce, bool represents, bool hasPasskey, bool passkeySession, bool proven, string change) =>
        RepresentativeRules.PasskeyChange(inForce, represents, hasPasskey, passkeySession, proven).ToString().ShouldBe(change);

    [Theory]
    [InlineData("Identity:RepresentativesFrom", "\"2027-02-01\"", false, "off", "setting.needs-identity")]
    [InlineData("Identity:RepresentativesFrom", "\"2027-02-01\"", true, "off", null)]
    [InlineData("Identity:RepresentativesFrom", "\"off\"", false, "2027-02-01", null)]
    [InlineData("Identity:Enabled", "false", true, "2027-02-01", "setting.identity-in-use")]
    [InlineData("Identity:Enabled", "false", true, "off", null)]
    [InlineData("Identity:Enabled", "true", false, "2027-02-01", null)]
    public void The_day_and_confirming_are_changed_only_so_that_they_hold_together(string key, string value, bool enabled, string from, string? conflict) =>
        SettingKeys.Conflict(key, JsonDocument.Parse(value).RootElement, enabled, from).ShouldBe(conflict);

    [Theory]
    [InlineData("\"off\"", true)]
    [InlineData("\"2027-02-01\"", true)]
    [InlineData("\"2027-2-1\"", false)]
    [InlineData("\"\"", false)]
    [InlineData("20270201", false)]
    public void The_day_is_a_date_or_off(string value, bool valid) =>
        SettingKeys.IdentityRepresentativesFrom.IsValid(JsonDocument.Parse(value).RootElement).ShouldBe(valid);
}
