using System.Text.Json.Serialization;

namespace BatteryHelper.Core;

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    [JsonIgnore] public int Width => Right - Left;
    [JsonIgnore] public int Height => Bottom - Top;
    public bool Intersects(PixelRect other) => Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;
}

public readonly record struct PixelSize(int Width, int Height);

public static class Placement
{
    public static PixelRect? FindTaskbarSlot(PixelRect monitor, PixelRect? taskbar,
        IReadOnlyList<PixelRect> occupied, bool reliable, Corner corner, int width, int height, int margin) =>
        FindTaskbarSlotTiered(monitor, taskbar, occupied, reliable, corner, [new PixelSize(width, height)], margin) is { } found
            ? found.Rect
            : null;

    public static (PixelRect Rect, int Tier)? FindTaskbarSlotTiered(PixelRect monitor, PixelRect? taskbar,
        IReadOnlyList<PixelRect> occupied, bool reliable, Corner corner, IReadOnlyList<PixelSize> sizes, int margin)
    {
        if (taskbar is not { } bar || !reliable || bar.Width <= bar.Height ||
            bar.Top < monitor.Top + monitor.Height / 2) return null;
        var blocks = occupied.Where(rect => rect.Intersects(bar)).OrderBy(rect => rect.Left).ToArray();
        for (var tier = 0; tier < sizes.Count; tier++) {
            var size = sizes[tier];
            if (size.Width <= 0 || size.Height <= 0 || bar.Height < size.Height) continue;
            var slot = FindInBar(bar, blocks, corner, size.Width, size.Height, margin);
            if (slot is { } rect) return (rect, tier);
        }
        return null;
    }

    private static PixelRect? FindInBar(PixelRect bar, IReadOnlyList<PixelRect> blocks, Corner corner,
        int width, int height, int margin)
    {
        var gaps = new List<(int Left, int Right)>();
        var cursor = bar.Left + margin;
        foreach (var block in blocks) {
            if (block.Left - margin > cursor) gaps.Add((cursor, block.Left - margin));
            cursor = Math.Max(cursor, block.Right + margin);
        }
        if (cursor < bar.Right - margin) gaps.Add((cursor, bar.Right - margin));
        var middle = bar.Left + bar.Width / 2;
        var candidates = gaps.Where(gap => gap.Right - gap.Left >= width &&
            (corner == Corner.Left ? gap.Left + width <= middle : gap.Right - width >= middle)).ToArray();
        if (candidates.Length == 0) return null;
        var gap = corner == Corner.Left ? candidates[0] : candidates[^1];
        var left = corner == Corner.Left ? gap.Left : gap.Right - width;
        var top = bar.Top + (bar.Height - height) / 2;
        return new(left, top, left + width, top + height);
    }
}
