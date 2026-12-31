using System.Reflection;
using Bunit;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 6.6 (owner, 2026-12-24): one note under both sides' numbers, of the confirmed persons or of the accounts older than 30
/// days, never both; and none where every account is older (owner, 2026-12-28).
/// </summary>
public sealed class SideNoteTests : BunitContext
{
    public SideNoteTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        MeFakes.Add(Services);
        Services.AddSingleton(DispatchProxy.Create<IAppealsApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<IModerationApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<IFollowsApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<IMyBillsApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<Lt2.Api.Contracts.Me.IIdentityConfirmationApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<Lt2.Api.Contracts.Digests.IDigestsApi, ApiFake>());
        AddAuthorization();
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    /// <summary>Under the numbers only the confirmed persons; the accounts' age is behind the "i" beside "Dalyviai" (design 6.6).</summary>
    [Theory]
    [InlineData(null, null, null, true)]
    [InlineData(1240, 860, "Iš jų patvirtinti asmenys: 1 240 už · 860 prieš", false)]
    [InlineData(1240, null, "Iš jų patvirtinti asmenys: 1 240 už", false)]
    [InlineData(null, 860, "Iš jų patvirtinti asmenys: 860 prieš", false)]
    public void The_confirmed_persons_replace_the_30_day_counts_of_both_sides(int? ofFor, int? ofAgainst, string? note, bool saysOlder)
    {
        var figures = Render<BillSides>(p => p.Add(c => c.Number, "XVP-0412").Add(c => c.Status, "open").Add(c => c.Threshold, new ThresholdResponse(100, "default", null, 11080, true, false)).Add(c => c.Surge, new SurgeResponse(40, 24))
            .Add(c => c.Counts, new SideCountsResponse(6800, 6150, 4280, 3900) { ForConfirmed = ofFor, AgainstConfirmed = ofAgainst }));

        figures.FindAll("#sides-note").Select(n => Plain(n.TextContent)).ShouldBe(note is null ? [] : [note]);
        Plain(figures.Find("#participants-what-panel").TextContent)
            .Contains("Iš jų paskyros, senesnės nei 30 d.: 6 150 už · 3 900 prieš.", StringComparison.Ordinal).ShouldBe(saysOlder);
        figures.Find("#surge-note").TextContent.Contains("senesnes nei 30 dienų", StringComparison.Ordinal).ShouldBe(saysOlder);
    }

    private static string Plain(string text) => text.Replace('\u00a0', ' ');
}
