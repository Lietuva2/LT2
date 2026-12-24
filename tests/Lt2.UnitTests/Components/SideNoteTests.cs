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
/// Design 6.6 (owner, 2026-12-24): one note under each side's number, of the confirmed persons or of the accounts older than 30 days,
/// never both, and the same kind on both sides.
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
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    [Theory]
    [InlineData(null, null, "iš jų 6 150 – paskyros senesnės nei 30 d.", "iš jų 3 900 – paskyros senesnės nei 30 d.", true)]
    [InlineData(1240, 860, "iš jų patvirtintų asmenų: 1 240", "iš jų patvirtintų asmenų: 860", false)]
    [InlineData(1240, null, "iš jų patvirtintų asmenų: 1 240", "", false)]
    [InlineData(null, 860, "", "iš jų patvirtintų asmenų: 860", false)]
    public void The_confirmed_persons_replace_the_30_day_counts_on_both_sides(int? ofFor, int? ofAgainst, string forNote, string againstNote, bool saysOlder)
    {
        var figures = Render<SideFigures>(p => p.Add(c => c.Number, "XVP-0412").Add(c => c.Status, "open").Add(c => c.Surge, new SurgeResponse(40, 24))
            .Add(c => c.Counts, new SideCountsResponse(6800, 6150, 4280, 3900) { ForConfirmed = ofFor, AgainstConfirmed = ofAgainst }));

        Note(figures, "for").ShouldBe(forNote);
        Note(figures, "against").ShouldBe(againstNote);
        figures.Find("#surge-note").TextContent.Contains("senesnes nei 30 dienų", StringComparison.Ordinal).ShouldBe(saysOlder);
    }

    private static string Note(IRenderedComponent<SideFigures> figures, string side) =>
        string.Join("|", figures.FindAll($"#count-{side} .small").Select(n => n.TextContent.Replace('\u00a0', ' ')));
}
