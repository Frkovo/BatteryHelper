using BatteryHelper.Core;
using Xunit;

namespace BatteryHelper.Tests;

public sealed class TieredPlacementTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect Bar = new(0, 1032, 1920, 1080);
    private static readonly PixelSize[] Sizes = [new(248, 44), new(140, 26), new(80, 24)];

    [Fact]
    public void LargestTierThatFitsIsChosen()
    {
        PixelRect[] occupied = [new(0, 1032, 700, 1080), new(860, 1032, 1920, 1080)];
        var choice = Placement.FindTaskbarSlotTiered(Monitor, Bar, occupied, true, Corner.Left, Sizes, 8);
        Assert.NotNull(choice);
        Assert.Equal(1, choice!.Value.Tier);
        Assert.True(choice.Value.Rect.Width >= 140);
    }

    [Fact]
    public void SmallestTierIsUsedWhenOnlyItFits()
    {
        PixelRect[] occupied = [new(0, 1032, 700, 1080), new(796, 1032, 1920, 1080)];
        var choice = Placement.FindTaskbarSlotTiered(Monitor, Bar, occupied, true, Corner.Left, Sizes, 8);
        Assert.NotNull(choice);
        Assert.Equal(2, choice!.Value.Tier);
    }

    [Fact]
    public void ShortTaskbarSkipsTallTiers()
    {
        var bar = new PixelRect(0, 1056, 1920, 1080);
        PixelRect[] occupied = [new(0, 1056, 700, 1080), new(796, 1056, 1920, 1080)];
        var choice = Placement.FindTaskbarSlotTiered(Monitor, bar, occupied, true, Corner.Left, Sizes, 8);
        Assert.NotNull(choice);
        Assert.Equal(2, choice!.Value.Tier);
        Assert.Equal(24, choice.Value.Rect.Height);
    }

    [Fact]
    public void RightCornerUsesRightmostGap()
    {
        PixelRect[] occupied = [new(0, 1032, 100, 1080), new(1600, 1032, 1920, 1080)];
        var choice = Placement.FindTaskbarSlotTiered(Monitor, Bar, occupied, true, Corner.Right, Sizes, 8);
        Assert.NotNull(choice);
        Assert.True(choice!.Value.Rect.Right <= 1592);
        Assert.True(choice.Value.Rect.Left >= 960);
    }

    [Fact]
    public void NoSlotWhenTaskbarIsFull()
    {
        Assert.Null(Placement.FindTaskbarSlotTiered(Monitor, Bar, [Bar], true, Corner.Left, Sizes, 8));
    }

    [Fact]
    public void UnreliableOccupancyStillRefusesToPlace()
    {
        Assert.Null(Placement.FindTaskbarSlotTiered(Monitor, Bar, [], false, Corner.Left, Sizes, 8));
    }
}

public sealed class PlacementTrackerTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect Bar = new(0, 1032, 1920, 1080);
    private static readonly PixelSize[] Sizes = [new(248, 44), new(140, 26), new(80, 24)];
    private static readonly DateTimeOffset Now = TestData.Now;

    private static PlacementTracker Placed()
    {
        var tracker = new PlacementTracker();
        PixelRect[] occupied = [new(0, 1032, 700, 1080), new(860, 1032, 1920, 1080)];
        Assert.NotNull(tracker.Evaluate(Monitor, Bar, occupied, true, Corner.Left, Sizes, 8, Now));
        return tracker;
    }

    [Fact]
    public void ReliablePlacementIsRememberedAndCanBeRetainedForThirtySeconds()
    {
        var tracker = Placed();
        var retained = tracker.Evaluate(Monitor, Bar, [Bar], true, Corner.Left, Sizes, 8, Now.AddSeconds(10));
        Assert.NotNull(retained);
        Assert.True(retained!.Value.Retained);
        Assert.False(retained.Value.Stale);
        Assert.Null(tracker.Evaluate(Monitor, Bar, [Bar], true, Corner.Left, Sizes, 8, Now.AddSeconds(31)));
    }

    [Fact]
    public void UnreliableOccupancyRetainsLastValidatedSlotForTenMinutes()
    {
        var tracker = Placed();
        var retained = tracker.Evaluate(Monitor, Bar, [], false, Corner.Left, Sizes, 8, Now.AddMinutes(5));
        Assert.NotNull(retained);
        Assert.True(retained!.Value.Retained);
        Assert.True(retained.Value.Stale);
        Assert.Null(tracker.Evaluate(Monitor, Bar, [], false, Corner.Left, Sizes, 8, Now.AddMinutes(11)));
    }

    [Fact]
    public void ChangedTaskbarOrCornerOrSizesInvalidatesRetention()
    {
        var tracker = Placed();
        Assert.Null(tracker.Evaluate(Monitor, new PixelRect(0, 1020, 1920, 1080), [], false, Corner.Left, Sizes, 8, Now));
        Assert.Null(tracker.Evaluate(Monitor, Bar, [], false, Corner.Right, Sizes, 8, Now));
        Assert.Null(tracker.Evaluate(Monitor, Bar, [], false, Corner.Left, [new(200, 44)], 8, Now));
    }

    [Fact]
    public void FirstEvaluationWithoutKnownSlotReturnsNull()
    {
        var tracker = new PlacementTracker();
        Assert.Null(tracker.Evaluate(Monitor, Bar, [], false, Corner.Left, Sizes, 8, Now));
    }

    [Fact]
    public void SuccessfulPlacementIsCounted()
    {
        var tracker = Placed();
        Assert.Equal(1, tracker.Placements);
        Assert.NotNull(tracker.LastGood);
        Assert.Equal(Now, tracker.LastGoodAt);
    }
}

public sealed class PlacementCacheTests
{
    [Fact]
    public void PlacementCacheRoundTripsAndExpires()
    {
        var directory = Path.Combine(Path.GetTempPath(), "batteryhelper-tests-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "placement.json");
        try {
            var monitor = new PixelRect(0, 0, 1920, 1080);
            var bar = new PixelRect(0, 1032, 1920, 1080);
            var entry = new PlacementCacheEntry(monitor, bar, Corner.Left, 96,
                [new PixelRect(0, 1032, 700, 1080), new(860, 1032, 1920, 1080)], TestData.Now);
            PlacementCache.Save(path, entry);
            var restored = PlacementCache.Load(path);
            Assert.NotNull(restored);
            Assert.Equal(monitor, restored!.Monitor);
            Assert.Equal(bar, restored.Taskbar);
            Assert.Equal(2, restored.Occupied.Length);
            Assert.True(PlacementCache.IsUsable(restored, monitor, bar, Corner.Left, 96, TestData.Now.AddMinutes(1), TimeSpan.FromMinutes(10)));
            Assert.False(PlacementCache.IsUsable(restored, monitor, bar, Corner.Right, 96, TestData.Now.AddMinutes(1), TimeSpan.FromMinutes(10)));
            Assert.False(PlacementCache.IsUsable(restored, monitor, bar, Corner.Left, 96, TestData.Now.AddMinutes(11), TimeSpan.FromMinutes(10)));
        } finally {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void CorruptPlacementCacheIsIgnored()
    {
        var path = Path.Combine(Path.GetTempPath(), "batteryhelper-corrupt-" + Guid.NewGuid().ToString("N") + ".json");
        try {
            File.WriteAllText(path, "{not json");
            Assert.Null(PlacementCache.Load(path));
        } finally {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
