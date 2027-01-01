using System.Reflection;
using Lt2.Notifications.Follows;
using Lt2.SharedKernel;
using Microsoft.Extensions.Caching.Memory;

namespace Lt2.UnitTests;

/// <summary>Design 8.35.1: the active bills under a member's own news are read once a minute for everyone.</summary>
public sealed class ActiveBillsTests
{
    [Fact]
    public async Task Members_who_come_together_when_the_list_has_expired_share_one_reading()
    {
        var bills = DispatchProxy.Create<IBillCatalogue, SlowCatalogue>();
        var catalogue = (SlowCatalogue)(object)bills;
        using var cache = new MemoryCache(new MemoryCacheOptions());
        // No bill is active, so neither the events nor the records are asked.
        ActiveBills OfRequest() => new(null!, bills, null!, cache, TimeProvider.System);

        var pages = Enumerable.Range(0, 8).Select(_ => OfRequest().NewestAsync(TestContext.Current.CancellationToken)).ToList();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        catalogue.Answer.SetResult([]);
        await Task.WhenAll(pages);
        Assert.Equal(1, catalogue.Reads);

        cache.Remove(ActiveBills.CacheKey);
        await OfRequest().NewestAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, catalogue.Reads);
    }

    [Fact]
    public async Task A_reading_that_was_given_up_does_not_stop_the_next_one()
    {
        var bills = DispatchProxy.Create<IBillCatalogue, SlowCatalogue>();
        var catalogue = (SlowCatalogue)(object)bills;
        using var cache = new MemoryCache(new MemoryCacheOptions());
        catalogue.Answer.SetCanceled(TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ActiveBills(null!, bills, null!, cache, TimeProvider.System).NewestAsync(TestContext.Current.CancellationToken));

        catalogue.Answer = new();
        catalogue.Answer.SetResult([]);
        Assert.Empty(await new ActiveBills(null!, bills, null!, cache, TimeProvider.System).NewestAsync(TestContext.Current.CancellationToken));
    }

    public class SlowCatalogue : DispatchProxy
    {
        private int _reads;

        public int Reads => _reads;

        public TaskCompletionSource<IReadOnlyList<BillFacts>> Answer { get; set; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Assert.Equal(nameof(IBillCatalogue.ActiveAsync), targetMethod!.Name);
            Interlocked.Increment(ref _reads);
            return Answer.Task;
        }
    }
}
