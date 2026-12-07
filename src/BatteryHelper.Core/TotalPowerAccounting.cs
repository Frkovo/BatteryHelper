namespace BatteryHelper.Core;

public sealed record PowerPart(string Label, double? Watts, string? Note = null);

/// <summary>
/// Whole-device power. On battery the discharge rate is a real measurement. On external
/// power there is usually no input sensor, so consumption is estimated as
///   processor package (cores + integrated GPU, counted once) + discrete GPU + platform overhead,
/// where the overhead (screen, memory, storage, regulators…) is learned on battery by
/// <see cref="OverheadLearner"/>. Adapter input additionally includes battery charging.
/// </summary>
public static class TotalPowerAccounting
{
    public const string InputCoverage = "整机输入（估算：整机功耗 + 电池充电）";
    public const string TotalCoverage = "整机功耗（估算：处理器 + 独显 + 其他部件）";
    public const double TrickleChargeWatts = 0.3;

    public static bool IsEstimate(PowerReading? reading) =>
        reading is not null && reading.Coverage is InputCoverage or TotalCoverage;

    /// <summary>Adapter input: measured if a sensor exists, else consumption estimate + charging.</summary>
    public static PowerReading Input(PowerSnapshot raw, DateTimeOffset now)
    {
        var sample = raw.Fresh(now);
        var input = sample.InputPower.Fresh(now);
        if (IsUsable(input)) return input with { Coverage = "电源整机输入" };
        if (sample.Supply == SupplyState.Discharging)
            return PowerReading.Missing("整机输入", InputCoverage, "正在放电，适配器没有输入功率。", now);

        var consumption = Estimate(sample, now, out var notes);
        if (consumption is null)
            return PowerReading.Missing("整机输入", InputCoverage, "处理器功率不可用，无法估算整机输入。", now);
        var total = consumption.Value;
        var source = "处理器 + 独显 + 其他部件";
        if (sample.Supply == SupplyState.Charging) {
            var battery = sample.BatteryPower.Fresh(now);
            if (IsUsable(battery)) { total += battery.Watts!.Value; source += " + 电池充电"; }
            else notes.Add("电池充电功率不可用，估算可能偏低。");
        }
        return PowerReading.Measured(total, source + "（估算）", InputCoverage, now) with { Reason = string.Join(" ", notes) };
    }

    /// <summary>What the machine itself consumes (battery charging excluded).</summary>
    public static PowerReading Total(PowerSnapshot raw, DateTimeOffset now)
    {
        var sample = raw.Fresh(now);
        var input = sample.InputPower.Fresh(now);
        if (IsUsable(input) && sample.Supply != SupplyState.Discharging) {
            var charge = sample.Supply == SupplyState.Charging ? sample.BatteryPower.Fresh(now) : null;
            var watts = input.Watts!.Value - (IsUsable(charge) ? charge!.Watts!.Value : 0);
            return input with { Watts = Math.Max(0, watts), Coverage = "电源整机输入" };
        }

        if (sample.Supply == SupplyState.Discharging) {
            var battery = sample.BatteryPower.Fresh(now);
            if (IsUsable(battery))
                return battery with {
                    Coverage = "电池放电（≈整机功耗）",
                    Reason = "放电时电池输出即整机功耗，是实测值。",
                };
        }

        var estimate = Estimate(sample, now, out var notes);
        if (estimate is null)
            return PowerReading.Missing("整机功耗", TotalCoverage, "处理器功率不可用，无法估算整机功耗。", now);
        if (sample.Supply == SupplyState.Discharging) notes.Add("电池放电功率暂不可用，改用估算。");
        return PowerReading.Measured(estimate.Value, "处理器 + 独显 + 其他部件（估算）", TotalCoverage, now)
            with { Reason = string.Join(" ", notes) };
    }

    public static PowerReading CpuPlusGpu(PowerSnapshot raw, DateTimeOffset now)
    {
        var sample = raw.Fresh(now);
        var notes = new List<string>();
        var measured = Measured(sample, now, notes);
        if (measured is null)
            return PowerReading.Missing("CPU+GPU", "CPU + GPU", "处理器功率不可用，无法计算合计。", now);
        var reason = notes.Count == 0 ? null : string.Join(" ", notes);
        return PowerReading.Measured(measured.Value, "处理器封装 + 独显", "处理器封装（含核显）+ 独显", now) with { Reason = reason };
    }

    /// <summary>
    /// Parts of the whole-device figure for the UI. When the total is measured, the
    /// overhead row is the measured remainder instead of the model.
    /// </summary>
    public static IReadOnlyList<PowerPart> Breakdown(PowerSnapshot raw, DateTimeOffset now)
    {
        var sample = raw.Fresh(now);
        var parts = new List<PowerPart>();
        var cpu = sample.CpuPower.Fresh(now);
        var igpu = IntegratedDomain(sample, now);
        parts.Add(new("CPU", IsUsable(cpu) ? cpu.Watts : null));
        if (igpu is not null) parts.Add(new("核显", IsUsable(igpu) ? igpu.Watts : null));
        var gpu = sample.GpuPower.Fresh(now);
        if (sample.GpuIsIntegrated == false) parts.Add(new("独显", IsUsable(gpu) ? gpu.Watts : null));

        var total = Total(sample, now);
        var measured = Measured(sample, now);
        double? others = null;
        if (measured is { } known) {
            others = IsEstimate(total)
                ? Model(sample).Estimate(known)
                : total.Watts is { } watts && watts >= known ? watts - known : null;
        }
        parts.Add(new("屏幕、内存及其他", others, IsEstimate(total) ? Model(sample).Describe() : "实测总量减去处理器与显卡"));
        return parts;
    }

    /// <summary>Processor package (integrated GPU counted once) + discrete GPU, in watts.</summary>
    public static double? Measured(PowerSnapshot sample, DateTimeOffset now) => Measured(sample, now, []);

    public static PlatformOverhead Model(PowerSnapshot sample) => sample.Overhead ?? PlatformOverhead.Default;

    private static double? Estimate(PowerSnapshot sample, DateTimeOffset now, out List<string> notes)
    {
        notes = [];
        var measured = Measured(sample, now, notes);
        if (measured is null) return null;
        var model = Model(sample);
        notes.Insert(0, model.Describe() + "。");
        return measured.Value + model.Estimate(measured.Value);
    }

    // Package power covers cores, uncore and the integrated graphics domain. Use it
    // when present; otherwise rebuild it from CPU (graphics removed) + graphics.
    private static double? Measured(PowerSnapshot sample, DateTimeOffset now, List<string> notes)
    {
        double total;
        var package = sample.CpuPackagePower?.Fresh(now);
        var cpu = sample.CpuPower.Fresh(now);
        if (IsUsable(package)) total = package!.Watts!.Value;
        else if (IsUsable(cpu)) {
            total = cpu.Watts!.Value;
            if (cpu.Coverage == CpuPowerAccounting.Coverage) {
                var igpu = sample.IntegratedGpuPower?.Fresh(now);
                if (IsUsable(igpu)) total += igpu!.Watts!.Value;
                else notes.Add("核显功率不可用，估算可能偏低。");
            }
        } else return null;

        var gpu = sample.GpuPower.Fresh(now);
        switch (sample.GpuIsIntegrated) {
            case false when IsUsable(gpu): total += gpu.Watts!.Value; break;
            case false: notes.Add("独显功率不可用，未加入估算。"); break;
            case null when IsUsable(gpu): notes.Add("GPU 类型未知，未加入估算以避免重复相加。"); break;
        }
        return total;
    }

    private static PowerReading? IntegratedDomain(PowerSnapshot sample, DateTimeOffset now) =>
        sample.CpuPower.Coverage == CpuPowerAccounting.Coverage || sample.IntegratedGpuPower is { Status: ReadingStatus.Available }
            ? (sample.IntegratedGpuPower ?? PowerReading.Missing("核显", "核显", "未提供核显域。", now)).Fresh(now)
            : null;

    public static bool IsUsable(PowerReading? reading) =>
        reading is { Status: ReadingStatus.Available, Watts: { } watts } && double.IsFinite(watts) && watts >= 0;
}
