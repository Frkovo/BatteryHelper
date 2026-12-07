using System.Text.Json;
using System.Text.Json.Serialization;

namespace BatteryHelper.Core;

public enum Corner { Left, Right }
public enum DisplayMode { Power, Temperature, PowerTemperature, Load, Custom }
public enum DisplayLayout { TwoLine, OneLine }
public enum DisplayDensity { Standard, Compact }
public enum TemperatureUnit { Celsius, Fahrenheit }

public sealed record AppSettings
{
    public Corner Corner { get; init; } = Corner.Left;
    public string? MonitorDevice { get; init; }
    public bool Visible { get; init; } = true;
    public bool HideOnFullscreen { get; init; } = true;
    public bool AutoStart { get; init; } = true;

    public DisplayMode Mode { get; init; } = DisplayMode.Power;
    public DisplayLayout Layout { get; init; } = DisplayLayout.TwoLine;
    public DisplayDensity Density { get; init; } = DisplayDensity.Standard;
    public bool ShowIcon { get; init; } = true;
    public bool AutoShrink { get; init; } = true;
    public bool CycleEnabled { get; init; }
    public DisplayMode[] CycleModes { get; init; } = [DisplayMode.Power, DisplayMode.Temperature, DisplayMode.PowerTemperature, DisplayMode.Load];
    public int CycleSeconds { get; init; } = 5;
    public string[] Line1 { get; init; } = [];
    public string[] Line2 { get; init; } = [];
    public TemperatureUnit Temperature { get; init; } = TemperatureUnit.Celsius;
    public bool ColorizeSeverity { get; init; } = true;
    public double WindowWidth { get; init; } = 980;
    public double WindowHeight { get; init; } = 720;
    public bool WindowMaximized { get; init; }

    [JsonIgnore] public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BatteryHelper");
    [JsonIgnore] public static string FilePath => Path.Combine(DirectoryPath, "settings.json");
    [JsonIgnore] public static string PlacementPath => Path.Combine(DirectoryPath, "placement.json");

    public static AppSettings Load()
    {
        try {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
            return settings.Normalize();
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(DirectoryPath);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(Normalize(), new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, FilePath, true);
    }

    /// <summary>Keeps old or hand-edited settings within the supported shape.</summary>
    public AppSettings Normalize()
    {
        var mode = Enum.IsDefined<DisplayMode>(Mode) ? Mode : DisplayMode.Power;
        var layout = Enum.IsDefined<DisplayLayout>(Layout) ? Layout : DisplayLayout.TwoLine;
        var density = Enum.IsDefined<DisplayDensity>(Density) ? Density : DisplayDensity.Standard;
        var temperature = Enum.IsDefined<TemperatureUnit>(Temperature) ? Temperature : TemperatureUnit.Celsius;
        var cycle = (CycleModes ?? [])
            .Where(Enum.IsDefined<DisplayMode>)
            .Distinct()
            .Take(4)
            .ToArray();
        if (cycle.Length == 0) cycle = [DisplayMode.Power, DisplayMode.Temperature, DisplayMode.PowerTemperature, DisplayMode.Load];
        return this with {
            Mode = mode, Layout = layout, Density = density, Temperature = temperature,
            CycleModes = cycle, CycleSeconds = Math.Clamp(CycleSeconds, 2, 60),
            Line1 = Clean(Line1), Line2 = Clean(Line2),
            WindowWidth = Math.Clamp(WindowWidth, 560, 2400), WindowHeight = Math.Clamp(WindowHeight, 360, 1600),
        };
    }

    private static string[] Clean(string[]? ids) => (ids ?? [])
        .Where(id => !string.IsNullOrWhiteSpace(id))
        .Select(id => id.Trim())
        .Distinct(StringComparer.Ordinal)
        .Take(3)
        .ToArray();
}
