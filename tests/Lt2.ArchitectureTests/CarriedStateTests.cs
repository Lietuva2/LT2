using System.Reflection;
using Lt2.Web.Client;
using Microsoft.AspNetCore.Components;

namespace Lt2.ArchitectureTests;

/// <summary>
/// What the server read for an island travels into the page as persisted component state. In .NET 10 a state that arrives
/// with an enhanced navigation while WebAssembly already runs (a list, then a bill's page) is handed only to a property marked
/// <c>[PersistentState(AllowUpdates = true)]</c> (<c>RestoreContext.ValueUpdate</c>); without it the island reads again over
/// HTTP what the server has just rendered, and the part may blank and fill again. So every carried property allows updates,
/// except the few that fill a form the person edits once on start: an update there would leave the form and its source apart.
/// </summary>
public sealed class CarriedStateTests
{
    /// <summary>Carried once, into fields of a form (<c>Fill</c>/<c>Take</c> on start): no updates.</summary>
    private static readonly HashSet<string> FillsAForm = new(StringComparer.Ordinal)
    {
        "Lt2.Web.Client.Pages.MyProfile.Mine",
        "Lt2.Web.Client.Pages.IntroductionAdmin.State",
        "Lt2.Web.Client.Pages.PledgeAdmin.Campaigns",
    };

    [Fact]
    public void Every_carried_property_takes_the_state_an_enhanced_navigation_brings()
    {
        var carried = typeof(ClientAssembly).Assembly.GetTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Select(p => (Name: t.FullName + "." + p.Name, Attribute: p.GetCustomAttribute<PersistentStateAttribute>())))
            .Where(p => p.Attribute is not null)
            .ToList();

        carried.Count.ShouldBeGreaterThan(40, "the check finds the islands' carried properties");
        carried.Where(p => FillsAForm.Contains(p.Name)).Select(p => p.Name).Order(StringComparer.Ordinal)
            .ShouldBe(FillsAForm.Order(StringComparer.Ordinal), "the form-filling list names properties that exist");
        carried.Where(p => !FillsAForm.Contains(p.Name) && !p.Attribute!.AllowUpdates).Select(p => p.Name).ShouldBeEmpty(
            "mark it [PersistentState(AllowUpdates = true)], or put it on FillsAForm if it fills a form on start");
        carried.Where(p => FillsAForm.Contains(p.Name) && p.Attribute!.AllowUpdates).Select(p => p.Name).ShouldBeEmpty(
            "an update would leave the form apart from what it was filled from");
    }
}
