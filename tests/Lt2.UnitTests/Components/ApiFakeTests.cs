using System.Reflection;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;

namespace Lt2.UnitTests.Components;

/// <summary>
/// The component tests' fake API client is told its answers and asked about its calls by method name; a name its interface
/// does not have fails the test, so a check that a call is absent can still fail after the method is renamed.
/// </summary>
public sealed class ApiFakeTests
{
    private static ApiFake Appeals() => (ApiFake)(object)DispatchProxy.Create<IAppealsApi, ApiFake>();

    [Fact]
    public void A_method_the_interface_does_not_have_fails_where_it_is_named()
    {
        var fake = Appeals();

        Should.Throw<ArgumentException>(() => fake.On("GetMineAsyncc", ApiResult<MyBillRecordResponse>.Ok(new("for", [], null, [], null, true))));
        Should.Throw<ArgumentException>(() => fake.Calls.ShouldNotContain("TakeSideAsync"));
        Should.Throw<ArgumentException>(() => fake.Calls.Contains("TakeSideAsync"));
        Should.Throw<ArgumentException>(() => fake.Calls.IndexOf("TakeSideAsync"));
        Should.Throw<ArgumentException>(() => fake.Calls.CountOf("TakeSideAsync"));
        Should.Throw<ArgumentException>(() => fake.Calls.ShouldBe(["TakeSideAsync"]));
    }

    [Fact]
    public async Task A_method_the_interface_has_is_answered_and_counted()
    {
        var fake = Appeals();
        var mine = new MyBillRecordResponse("for", [], null, [], null, true);
        fake.On("GetMineAsync", ApiResult<MyBillRecordResponse>.Ok(mine));

        (await ((IAppealsApi)(object)fake).GetMineAsync("XVP-0412")).Value.ShouldBe(mine);

        fake.Calls.ShouldBe(["GetMineAsync"]);
        fake.Calls.CountOf("GetMineAsync").ShouldBe(1);
        fake.Calls.ShouldNotContain("TakePositionAsync");
    }
}
