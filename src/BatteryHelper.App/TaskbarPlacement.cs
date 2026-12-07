using System.Collections.Concurrent;
using BatteryHelper.Core;
using Forms = System.Windows.Forms;

namespace BatteryHelper.App;

internal readonly record struct PlacementResult(PixelRect Rect, bool TaskbarHidden, long ParentHandle,
    bool Embedded, string? Reason, int Tier, bool Retained, bool Stale, bool Waiting, int OccupancyCount,
    DateTimeOffset? OccupancyAt, PixelRect TaskbarRect, int Dpi);

internal static class TaskbarPlacement
{
    private sealed record Occupancy(PixelRect[] Rectangles, DateTimeOffset CapturedAt, PixelRect Taskbar, int Dpi);
    private static readonly ConcurrentDictionary<long, Occupancy> Cache = new();
    private static readonly ConcurrentDictionary<long, long> Queries = new();
    private static readonly ConcurrentDictionary<long, DateTimeOffset> NextRefresh = new();
    private static readonly OccupancyWorker Worker = new();
    private static readonly PlacementTracker Tracker = new();
    private static readonly object PersistGate = new();
    private static PlacementCacheEntry? _persisted;
    private static bool _restored;
    private static DateTimeOffset _lastPersist;
    private static long _generation;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HardTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PersistInterval = TimeSpan.FromSeconds(30);
    // With a live taskbar event hook, changes trigger an immediate query; polling is only a safety net.
    private static readonly TimeSpan IdleRefreshInterval = TimeSpan.FromSeconds(10);
    public static bool EventDriven { get; set; }
    private static readonly TimeSpan ConfirmInterval = TimeSpan.FromMilliseconds(300);
    private static readonly ConcurrentDictionary<long, PixelRect[]> Observed = new();
    public static int Unconfirmed { get; private set; }

    private static PixelRect[] Normalize(PixelRect[] rectangles) =>
        rectangles.Distinct().OrderBy(rect => rect.Left).ThenBy(rect => rect.Top).ThenBy(rect => rect.Right).ToArray();

    public static object State => new {
        Epoch = _generation,
        PendingQueries = Queries.Count,
        CachedTaskbars = Cache.Count,
        Worker.Restarts,
        Unconfirmed,
        EventDriven,
        Tracker = new {
            Tracker.Placements,
            HasLastGood = Tracker.LastGood is not null,
            LastGoodAgeSeconds = Tracker.LastGoodAt is { } at ? (DateTimeOffset.UtcNow - at).TotalSeconds : (double?)null,
            LastGoodTier = Tracker.LastGood?.Tier,
        },
        Persisted = _persisted is { } entry ? new {
            AgeSeconds = (DateTimeOffset.UtcNow - entry.CapturedAt).TotalSeconds,
            Rectangles = entry.Occupied.Length,
            entry.Dpi,
        } : null,
    };

    public static int PendingQueries => Queries.Count;
    public static int QueryRestarts => Worker.Restarts;
    public static int CachedTaskbars => Cache.Count;
    public static int Placements => Tracker.Placements;
    public static double? LastGoodAgeSeconds => Tracker.LastGoodAt is { } at ? (DateTimeOffset.UtcNow - at).TotalSeconds : null;
    public static int? LastGoodTier => Tracker.LastGood?.Tier;

    public static void Refresh()
    {
        Interlocked.Increment(ref _generation);
        NextRefresh.Clear();
    }

    public static void Reset()
    {
        Interlocked.Increment(ref _generation);
        Cache.Clear(); Queries.Clear(); NextRefresh.Clear(); Observed.Clear(); Tracker.Reset();
        lock (PersistGate) { _persisted = null; _restored = true; }
    }

    public static void Stop() => Worker.Dispose();

    private static void RefreshOccupancy(IntPtr taskbar, PixelRect taskbarRect, PixelRect monitor, Corner corner, int dpi)
    {
        var key = taskbar.ToInt64();
        var now = DateTimeOffset.UtcNow;
        if (NextRefresh.TryGetValue(key, out var next) && next > now) return;
        NextRefresh[key] = now + (EventDriven ? IdleRefreshInterval : RefreshInterval);
        if (!Queries.TryAdd(key, 0)) return;
        _ = Task.Run(async () => {
            try {
                var rectangles = Normalize(await Worker.Query(taskbar));
                if (rectangles.Length == 0) return;
                var captured = DateTimeOffset.UtcNow;
                // New occupancy shrinks free space at once; occupancy that disappeared is
                // released only after a second identical read, so icon animations and
                // half-finished relayouts never let the display overlap a button.
                var confirmed = Observed.TryGetValue(key, out var last) && last.SequenceEqual(rectangles);
                Observed[key] = rectangles;
                if (!confirmed && Cache.TryGetValue(key, out var prior) && prior.Taskbar == taskbarRect && !prior.Rectangles.SequenceEqual(rectangles)) {
                    Cache[key] = new Occupancy(Normalize(prior.Rectangles.Concat(rectangles).ToArray()), captured, taskbarRect, dpi);
                    NextRefresh[key] = captured + ConfirmInterval;
                    Unconfirmed++;
                    return;
                }
                Cache[key] = new Occupancy(rectangles, captured, taskbarRect, dpi);
                if (captured - _lastPersist >= PersistInterval) {
                    _lastPersist = captured;
                    PlacementCache.Save(AppSettings.PlacementPath,
                        new PlacementCacheEntry(monitor, taskbarRect, corner, dpi, rectangles, captured));
                }
            } finally { Queries.TryRemove(key, out _); }
        });
    }

    public static PlacementResult Calculate(Forms.Screen screen, Corner corner, IReadOnlyList<PixelSize> sizesDip)
    {
        var monitor = ToRect(screen.Bounds);
        var monitorHandle = Native.MonitorFromPoint(new(screen.Bounds.Left + 20, screen.Bounds.Top + 20), 2);
        var scale = Native.GetDpiForMonitor(monitorHandle, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96d : 1;
        var margin = (int)Math.Round(8 * scale);
        var sizes = sizesDip.Count == 0
            ? new[] { new PixelSize((int)Math.Round(220 * scale), (int)Math.Round(38 * scale)) }
            : sizesDip.Select(size => new PixelSize((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale))).ToArray();
        IntPtr taskbar = IntPtr.Zero;
        PixelRect? taskbarRect = null;
        Native.EnumWindows((window, _) => {
            if (Native.ClassName(window) is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) return true;
            if (Native.GetWindowRect(window, out var rect)) {
                var candidate = new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
                if (candidate.Intersects(monitor)) { taskbar = window; taskbarRect = candidate; }
            }
            return true;
        }, IntPtr.Zero);
        var hidden = taskbar != IntPtr.Zero && (!Native.IsWindowVisible(taskbar) ||
            taskbarRect is { } t && (Math.Min(t.Bottom, monitor.Bottom) - Math.Max(t.Top, monitor.Top) <= 3 ||
                Math.Min(t.Right, monitor.Right) - Math.Max(t.Left, monitor.Left) <= 3));
        if (taskbar == IntPtr.Zero || taskbarRect is null)
            return new(default, hidden, 0, false, "未找到任务栏。", 0, false, true, false, 0, null, default, (int)dpi);
        if (hidden)
            return new(default, true, taskbar.ToInt64(), false, "任务栏已隐藏或正在自动隐藏。", 0, false, true, false, 0, null, taskbarRect.Value, (int)dpi);

        var key = taskbar.ToInt64();
        var now = DateTimeOffset.UtcNow;
        EnsureRestored();
        if (!Cache.TryGetValue(key, out var occupancy) && SeedPersisted(key, taskbarRect.Value, monitor, corner, (int)dpi))
            Cache.TryGetValue(key, out occupancy);
        var age = occupancy is null ? TimeSpan.MaxValue : now - occupancy.CapturedAt;
        var reliable = occupancy is not null && age <= HardTtl;
        // RefreshOccupancy gates itself (2 s cadence, 300 ms while confirming a change,
        // immediately after a taskbar event cleared the schedule).
        RefreshOccupancy(taskbar, taskbarRect.Value, monitor, corner, (int)dpi);

        var choice = Tracker.Evaluate(monitor, taskbarRect.Value, occupancy?.Rectangles ?? [], reliable, corner, sizes, margin, now);
        if (choice is { } found) {
            return new(found.Rect, false, key, true, null, found.Tier, found.Retained, found.Stale, false,
                occupancy?.Rectangles.Length ?? 0, occupancy?.CapturedAt, taskbarRect.Value, (int)dpi);
        }
        var reason = occupancy is null
            ? "正在读取任务栏布局…"
            : reliable ? "任务栏当前没有足够的空位。" : "正在等待任务栏布局查询。";
        return new(default, false, key, false, reason, 0, false, !reliable, !reliable || occupancy is null,
            occupancy?.Rectangles.Length ?? 0, occupancy?.CapturedAt, taskbarRect.Value, (int)dpi);
    }

    private static void EnsureRestored()
    {
        if (_restored) return;
        lock (PersistGate) {
            if (_restored) return;
            _persisted = PlacementCache.Load(AppSettings.PlacementPath);
            _restored = true;
        }
    }

    private static bool SeedPersisted(long taskbarHandle, PixelRect taskbar, PixelRect monitor, Corner corner, int dpi)
    {
        PlacementCacheEntry? entry;
        lock (PersistGate) entry = _persisted;
        if (!PlacementCache.IsUsable(entry, monitor, taskbar, corner, dpi, DateTimeOffset.UtcNow, HardTtl)) return false;
        Cache[taskbarHandle] = new Occupancy(entry!.Occupied, entry.CapturedAt, entry.Taskbar, entry.Dpi);
        return true;
    }

    private static PixelRect ToRect(System.Drawing.Rectangle rectangle) =>
        new(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
}
