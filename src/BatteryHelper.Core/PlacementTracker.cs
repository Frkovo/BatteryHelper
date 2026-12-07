namespace BatteryHelper.Core;

public readonly record struct PlacementChoice(PixelRect Rect, int Tier, int Width, int Height, bool Retained, bool Stale);

/// <summary>
/// Keeps the last successful taskbar slot while UI Automation refreshes or the helper
/// process is being replaced. It never invents a slot that was not previously validated.
/// </summary>
public sealed class PlacementTracker
{
    private PixelRect _monitor;
    private PixelRect _taskbar;
    private Corner _corner;
    private PixelSize[] _sizes = [];
    private PlacementChoice? _last;
    private DateTimeOffset _lastAt;

    public int Placements { get; private set; }
    public PlacementChoice? LastGood => _last;
    public DateTimeOffset? LastGoodAt => _last is null ? null : _lastAt;

    public void Reset() { _last = null; _lastAt = default; }

    public PlacementChoice? Evaluate(PixelRect monitor, PixelRect? taskbar, IReadOnlyList<PixelRect> occupied,
        bool reliable, Corner corner, IReadOnlyList<PixelSize> sizes, int margin, DateTimeOffset now)
    {
        if (taskbar is not { } bar) return null;
        var same = _last is not null && _monitor == monitor && _taskbar == bar && _corner == corner && SameSizes(_sizes, sizes);
        if (reliable) {
            if (Placement.FindTaskbarSlotTiered(monitor, bar, occupied, true, corner, sizes, margin) is { } found) {
                var size = sizes[found.Tier];
                var choice = new PlacementChoice(found.Rect, found.Tier, size.Width, size.Height, false, false);
                Remember(monitor, bar, corner, sizes, choice, now);
                return choice;
            }
            if (same && now - _lastAt <= TimeSpan.FromSeconds(30))
                return _last!.Value with { Retained = true, Stale = false };
            return null;
        }
        if (same && now - _lastAt <= TimeSpan.FromMinutes(10))
            return _last!.Value with { Retained = true, Stale = true };
        return null;
    }

    private void Remember(PixelRect monitor, PixelRect taskbar, Corner corner, IReadOnlyList<PixelSize> sizes,
        PlacementChoice choice, DateTimeOffset now)
    {
        _monitor = monitor; _taskbar = taskbar; _corner = corner; _sizes = sizes.ToArray();
        _last = choice; _lastAt = now; Placements++;
    }

    private static bool SameSizes(IReadOnlyList<PixelSize> left, IReadOnlyList<PixelSize> right)
    {
        if (left.Count != right.Count) return false;
        for (var index = 0; index < left.Count; index++)
            if (left[index] != right[index]) return false;
        return true;
    }
}
