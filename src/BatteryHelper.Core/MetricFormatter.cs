using System.Globalization;

namespace BatteryHelper.Core;

public static class MetricFormatter
{
    private const double Kilo = 1024d;
    private const double Mega = Kilo * 1024d;
    private const double Giga = Mega * 1024d;
    private const double Tera = Giga * 1024d;

    public static string Missing(string unit) => string.IsNullOrEmpty(unit) || unit is "%" or "°C" or "°F" ? "—" : "—";

    public static string Format(double? value, SensorKind kind, string unit, int decimals, TemperatureUnit temperature)
    {
        if (value is not { } number || !double.IsFinite(number)) return "—";
        return kind switch {
            SensorKind.Temperature => Number(ToDisplayTemperature(number, temperature), decimals) + TemperatureSuffix(temperature),
            SensorKind.Data => FormatBytes(number, decimals, false),
            SensorKind.Throughput => FormatBytes(number, decimals, true),
            SensorKind.TimeSpan => FormatDuration(number),
            SensorKind.Energy => FormatEnergy(number, decimals),
            SensorKind.Frequency => FormatFrequency(number, decimals),
            SensorKind.Power => WithUnit(Number(number, decimals), "W"),
            SensorKind.Load or SensorKind.Level or SensorKind.Control or SensorKind.Humidity => WithUnit(Number(number, decimals), "%"),
            SensorKind.Voltage => WithUnit(Number(number, decimals), "V"),
            SensorKind.Current => WithUnit(Number(number, decimals), "A"),
            SensorKind.Fan => WithUnit(Number(number, decimals), "RPM"),
            SensorKind.Clock => WithUnit(Number(number, decimals), "MHz"),
            SensorKind.Flow => WithUnit(Number(number, decimals), "L/h"),
            SensorKind.Noise => WithUnit(Number(number, decimals), "dBA"),
            SensorKind.Conductivity => WithUnit(Number(number, decimals), "µS/cm"),
            SensorKind.Timing => WithUnit(Number(number, decimals), "ns"),
            SensorKind.Factor => Number(number, decimals),
            _ => WithUnit(Number(number, decimals), unit),
        };
    }

    public static string Numeric(double? value, int decimals) =>
        value is { } number && double.IsFinite(number) ? Number(number, decimals) : "—";

    public static double ToDisplayTemperature(double celsius, TemperatureUnit temperature) =>
        temperature == TemperatureUnit.Fahrenheit ? celsius * 9d / 5d + 32d : celsius;

    public static string TemperatureSuffix(TemperatureUnit temperature) =>
        temperature == TemperatureUnit.Fahrenheit ? "°F" : "°C";

    public static string FormatBytes(double bytes, int decimals, bool perSecond)
    {
        var suffix = perSecond ? "/s" : "";
        var magnitude = Math.Abs(bytes);
        if (magnitude >= Tera) return Number(bytes / Tera, decimals) + " TB" + suffix;
        if (magnitude >= Giga) return Number(bytes / Giga, decimals) + " GB" + suffix;
        if (magnitude >= Mega) return Number(bytes / Mega, decimals) + " MB" + suffix;
        if (magnitude >= Kilo) return Number(bytes / Kilo, decimals) + " KB" + suffix;
        return Number(bytes, 0) + " B" + suffix;
    }

    public static string FormatEnergy(double milliwattHours, int decimals)
    {
        var wattHours = milliwattHours / 1000d;
        return Math.Abs(wattHours) >= 1000
            ? Number(wattHours / 1000d, decimals) + " kWh"
            : Number(wattHours, decimals) + " Wh";
    }

    private static string FormatFrequency(double hertz, int decimals) =>
        Math.Abs(hertz) >= 1_000_000
            ? Number(hertz / 1_000_000d, decimals) + " MHz"
            : Number(hertz, decimals) + " Hz";

    public static string FormatDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) return "—";
        var time = TimeSpan.FromSeconds(seconds);
        if (time.TotalDays >= 1)
            return $"{(int)time.TotalDays}d {time.Hours}h {time.Minutes}m";
        if (time.TotalHours >= 1)
            return $"{(int)time.TotalHours}h {time.Minutes}m";
        if (time.TotalMinutes >= 1)
            return $"{(int)time.TotalMinutes}m {time.Seconds}s";
        return $"{time.Seconds}s";
    }

    private static string Number(double value, int decimals) =>
        value.ToString("F" + Math.Clamp(decimals, 0, 3), CultureInfo.InvariantCulture);

    private static string WithUnit(string number, string unit) =>
        string.IsNullOrEmpty(unit) ? number : unit == "%" ? number + unit : number + " " + unit;
}
