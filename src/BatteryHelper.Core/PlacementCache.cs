using System.Text.Json;

namespace BatteryHelper.Core;

public sealed record PlacementCacheEntry(PixelRect Monitor, PixelRect Taskbar, Corner Corner, int Dpi,
    PixelRect[] Occupied, DateTimeOffset CapturedAt);

/// <summary>Last validated taskbar occupancy, used to show the display immediately after a restart.</summary>
public static class PlacementCache
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static PlacementCacheEntry? Load(string path)
    {
        try {
            return JsonSerializer.Deserialize<PlacementCacheEntry>(File.ReadAllText(path), Options);
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) {
            return null;
        }
    }

    public static void Save(string path, PlacementCacheEntry entry)
    {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(entry, Options));
            File.Move(temporary, path, true);
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException) {
            // A placement cache is an optimization; never let it affect the display.
        }
    }

    public static bool IsUsable(PlacementCacheEntry? entry, PixelRect monitor, PixelRect taskbar, Corner corner,
        int dpi, DateTimeOffset now, TimeSpan maxAge) =>
        entry is not null && entry.Monitor == monitor && entry.Taskbar == taskbar && entry.Corner == corner &&
        entry.Dpi == dpi && now - entry.CapturedAt <= maxAge && now - entry.CapturedAt >= TimeSpan.FromMinutes(-1);
}
