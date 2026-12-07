using System.Globalization;

namespace BatteryHelper.Core;

public sealed record PowerPresentation(string Label, string Value, string Icon,
    string CpuValue, string GpuValue, string Description)
{
    public string PrimaryText => $"{Label} {Value}";
    public string SecondaryText => $"CPU {CpuValue}  ·  GPU {GpuValue}";

    public static (string Label, PowerReading? Reading, string Icon) Resolve(PowerSnapshot raw, DateTimeOffset? time = null) =>
        ResolveCore(raw.Fresh(time ?? DateTimeOffset.UtcNow));

    public static (string Label, PowerReading? Reading, string Icon) ResolveFresh(PowerSnapshot sample) =>
        ResolveCore(sample);

    private static (string Label, PowerReading? Reading, string Icon) ResolveCore(PowerSnapshot sample)
    {
        var now = sample.SampledAt;
        var inputAvailable = sample.InputPower.Status == ReadingStatus.Available;
        var charge = sample.BatteryPower.Fresh(now);
        // Windows keeps reporting "charging" while a charge limit holds the battery
        // (for example at 80 %). A ~0 W charge rate says nothing useful; show the
        // estimated draw from the adapter instead.
        var trickle = sample.Supply == SupplyState.Charging && TotalPowerAccounting.IsUsable(charge) &&
            charge.Watts < TotalPowerAccounting.TrickleChargeWatts;
        return sample.Supply switch {
            SupplyState.Discharging => ("放电", sample.BatteryPower, "battery"),
            SupplyState.Charging or SupplyState.ExternalPowerIdle or SupplyState.NoBattery when inputAvailable =>
                ("输入", sample.InputPower, "plug"),
            SupplyState.Charging when !trickle => ("充电", sample.BatteryPower, "bolt"),
            SupplyState.Charging or SupplyState.ExternalPowerIdle => ("接电", TotalPowerAccounting.Total(sample, now), "plug"),
            SupplyState.NoBattery => ("整机", TotalPowerAccounting.Total(sample, now), "plug"),
            _ => ("状态未知", sample.BatteryPower with { Watts = null, Status = ReadingStatus.Unavailable }, "battery")
        };
    }

    public static PowerPresentation From(PowerSnapshot raw, DateTimeOffset? time = null)
    {
        var sample = raw.Fresh(time ?? DateTimeOffset.UtcNow);
        var (label, reading, icon) = ResolveCore(sample);
        var value = reading is null ? "" : Format(reading);
        var reason = reading?.Reason ?? sample.StateReason ?? "";
        return new(label, value, icon, Format(sample.CpuPower), Format(sample.GpuPower), reason);
    }

    public static string Format(PowerReading reading) =>
        reading.Status == ReadingStatus.Available && reading.Watts is { } watts && double.IsFinite(watts)
            ? $"{(TotalPowerAccounting.IsEstimate(reading) ? "≈" : "")}{watts.ToString("F1", CultureInfo.InvariantCulture)} W" : "— W";
}

public static class BatteryRules
{
    public static double? ToWatts(int? milliwatts) => milliwatts is { } rate ? Math.Abs((double)rate) / 1000 : null;

    public static SupplyState Classify(BatteryPresence presence, int? milliwatts,
        bool charging, bool discharging, bool? externalPower)
    {
        if (presence == BatteryPresence.Unknown) return SupplyState.Unknown;
        if (presence == BatteryPresence.Absent) return SupplyState.NoBattery;
        if (milliwatts < 0 || discharging) return SupplyState.Discharging;
        if (milliwatts > 0 || charging) return SupplyState.Charging;
        if (externalPower == true) return SupplyState.ExternalPowerIdle;
        return SupplyState.Unknown;
    }
}
