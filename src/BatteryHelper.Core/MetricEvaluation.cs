namespace BatteryHelper.Core;

public sealed record MetricValue(
    MetricDefinition Definition,
    string Label,
    string ShortLabel,
    double? Value,
    string Text,
    string Unit,
    ReadingStatus Status,
    string? Reason,
    string Source,
    MetricSeverity Severity,
    DateTimeOffset? SampledAt)
{
    public bool IsAvailable => Status == ReadingStatus.Available && Value is { } value && double.IsFinite(value);
}

public sealed class MetricSet
{
    private readonly Dictionary<string, MetricValue> _values;
    internal MetricSet(Dictionary<string, MetricValue> values) => _values = values;
    public IReadOnlyDictionary<string, MetricValue> Values => _values;
    public int Count => _values.Count;
    public IEnumerable<MetricValue> All => _values.Values;
    public MetricValue? Get(string? id) => id is not null && _values.TryGetValue(id, out var value) ? value : null;
}

public static class MetricEvaluator
{
    public static MetricSet Evaluate(PowerSnapshot raw, AppSettings settings, DateTimeOffset? time = null)
    {
        var now = time ?? DateTimeOffset.UtcNow;
        var sample = raw.Fresh(now);
        var index = new HardwareIndex(sample);
        var values = new Dictionary<string, MetricValue>(StringComparer.Ordinal);
        foreach (var definition in MetricCatalog.All)
            values[definition.Id] = EvaluateDefinition(sample, definition, index, settings, now);
        foreach (var sensor in sample.Sensors ?? [])
            values[MetricCatalog.RawId(sensor.Id)] = EvaluateRaw(sample, sensor, index, settings);
        return new MetricSet(values);
    }

    public static MetricValue? EvaluateRaw(PowerSnapshot raw, string sensorId, AppSettings settings, DateTimeOffset? time = null)
    {
        var now = time ?? DateTimeOffset.UtcNow;
        var sample = raw.Fresh(now);
        var sensor = (sample.Sensors ?? []).FirstOrDefault(item => item.Id == sensorId);
        return sensor is null ? null : EvaluateRaw(sample, sensor, new HardwareIndex(sample), settings);
    }

    private static MetricValue EvaluateDefinition(PowerSnapshot sample, MetricDefinition definition,
        HardwareIndex index, AppSettings settings, DateTimeOffset now) => definition.Source switch {
        MetricSource.Sensor => EvaluateSelector(sample, definition, index, settings),
        MetricSource.PowerSupply => EvaluatePowerSupply(sample, definition, settings, now),
        MetricSource.PowerTotal => FromPower(definition, definition.Label, definition.ShortLabel,
            TotalPowerAccounting.Total(sample, now), settings),
        MetricSource.PowerInput => FromPower(definition, definition.Label, definition.ShortLabel,
            TotalPowerAccounting.Input(sample, now), settings),
        MetricSource.PowerCpu => FromPower(definition, definition.Label, definition.ShortLabel, sample.CpuPower, settings),
        MetricSource.PowerCpuPackage => FromPower(definition, definition.Label, definition.ShortLabel,
            sample.CpuPackagePower ?? PowerReading.Missing("LibreHardwareMonitor", "CPU 封装", "未提供 CPU 封装功率。", now), settings),
        MetricSource.PowerCpuIntegrated => FromPower(definition, definition.Label, definition.ShortLabel,
            sample.IntegratedGpuPower ?? PowerReading.Missing("LibreHardwareMonitor", "核显", "未提供同一封装的核显域。", now), settings),
        MetricSource.PowerGpu => FromPower(definition, definition.Label, definition.ShortLabel, sample.GpuPower, settings),
        MetricSource.PowerCpuGpu => FromPower(definition, definition.Label, definition.ShortLabel,
            TotalPowerAccounting.CpuPlusGpu(sample, now), settings),
        MetricSource.PowerBattery => EvaluateBattery(definition, sample, settings),
        MetricSource.PowerBatteryCharge => sample.Supply == SupplyState.Charging
            ? FromPower(definition, "充电", "充电", sample.BatteryPower, settings)
            : Missing(definition, "当前未在充电。", "Windows BatteryReport", settings),
        MetricSource.PowerBatteryDischarge => sample.Supply == SupplyState.Discharging
            ? FromPower(definition, "放电", "放电", sample.BatteryPower, settings)
            : Missing(definition, "当前未在放电。", "Windows BatteryReport", settings),
        MetricSource.PowerPsuInput => FromPower(definition, definition.Label, definition.ShortLabel, sample.InputPower, settings),
        MetricSource.BatteryPercent => EvaluateBatteryPercent(sample, definition, index, settings),
        MetricSource.BatteryHealth => EvaluateBatteryHealth(sample, definition, index, settings, now),
        MetricSource.GpuTemperatureProxy => EvaluateGpuTemperatureProxy(sample, definition, index, settings),
        MetricSource.SystemUptime => EvaluateUptime(definition, settings),
        _ => Missing(definition, "未支持的指标。", "BatteryHelper", settings),
    };

    private static MetricValue EvaluatePowerSupply(PowerSnapshot sample, MetricDefinition definition,
        AppSettings settings, DateTimeOffset now)
    {
        var (label, reading, _) = PowerPresentation.Resolve(sample, now);
        if (reading is null) {
            return new(definition, label, label, null, "", "W", ReadingStatus.Unavailable,
                sample.StateReason ?? "已接电但未充电。", "Windows BatteryReport", MetricSeverity.Normal, null);
        }
        var fresh = reading.Fresh(now);
        var available = TotalPowerAccounting.IsUsable(fresh);
        var value = available ? fresh.Watts : null;
        var text = available ? MetricFormatter.Format(value, SensorKind.Power, "W", definition.Decimals, settings.Temperature) : "— W";
        if (available && TotalPowerAccounting.IsEstimate(fresh)) text = "≈" + text;
        return new(definition, label, label, value, text, "W", fresh.Status, fresh.Reason,
            fresh.Source, MetricSeverity.Normal, fresh.SampledAt);
    }

    private static MetricValue EvaluateBattery(MetricDefinition definition, PowerSnapshot sample, AppSettings settings)
    {
        var label = sample.Supply switch {
            SupplyState.Charging => "充电",
            SupplyState.Discharging => "放电",
            _ => definition.Label,
        };
        return FromPower(definition, label, label, sample.BatteryPower, settings);
    }

    private static MetricValue EvaluateBatteryPercent(PowerSnapshot sample, MetricDefinition definition,
        HardwareIndex index, AppSettings settings)
    {
        if (sample.BatteryPercent is { } percent && double.IsFinite(percent)) {
            return new(definition, definition.Label, definition.ShortLabel, percent,
                MetricFormatter.Format(percent, SensorKind.Level, "%", 0, settings.Temperature), "%",
                ReadingStatus.Available, null, "Windows BatteryReport", MetricSeverity.Normal, sample.SampledAt);
        }
        var sensor = FindSensor(sample, index, HardwareFilter.Battery, SensorKind.Level, ["Charge Level"], true);
        if (sensor is { Value: { } value }) {
            return new(definition, definition.Label, definition.ShortLabel, value,
                MetricFormatter.Format(value, SensorKind.Level, "%", 0, settings.Temperature), "%",
                sensor.Status, sensor.Reason, SourceOf(index, sensor), MetricSeverity.Normal, sensor.SampledAt);
        }
        return Missing(definition, "电池接口没有提供电量。", "Windows BatteryReport", settings);
    }

    private static MetricValue EvaluateBatteryHealth(PowerSnapshot sample, MetricDefinition definition,
        HardwareIndex index, AppSettings settings, DateTimeOffset now)
    {
        var full = FindSensor(sample, index, HardwareFilter.Battery, SensorKind.Energy,
            ["Fully-Charged Capacity", "Full Charge Capacity"], true);
        var design = FindSensor(sample, index, HardwareFilter.Battery, SensorKind.Energy,
            ["Designed Capacity", "Design Capacity"], true);
        if (full?.Value is not { } fullValue || design?.Value is not { } designValue || designValue <= 0 ||
            !double.IsFinite(fullValue) || !double.IsFinite(designValue)) {
            return Missing(definition, "缺少电池满充/设计容量传感器。", "LibreHardwareMonitor · 电池", settings);
        }
        var health = Math.Clamp(100d * fullValue / designValue, 0, 200);
        return new(definition, definition.Label, definition.ShortLabel, health,
            MetricFormatter.Format(health, SensorKind.Level, "%", 0, settings.Temperature), "%",
            ReadingStatus.Available, null, "LibreHardwareMonitor · 电池容量", MetricSeverity.Normal,
            full.SampledAt < design.SampledAt ? full.SampledAt : design.SampledAt);
    }

    private static MetricValue EvaluateGpuTemperatureProxy(PowerSnapshot sample, MetricDefinition definition,
        HardwareIndex index, AppSettings settings)
    {
        var selector = new SensorSelector(HardwareFilter.Cpu, SensorKind.Temperature, ["CPU Package", "Package"],
            SensorAggregation.Max, ["Distance to TjMax"]);
        var candidates = SelectCandidates(sample, index, selector);
        if (candidates.Count == 0)
            return Missing(definition, "设备没有独立 GPU 温度传感器，CPU 封装温度也不可用。", "CPU 封装温度代理", settings);
        var chosen = candidates.OrderByDescending(sensor => sensor.Value).First();
        var value = chosen.Value!.Value;
        return new(definition, definition.Label, definition.ShortLabel, value,
            MetricFormatter.Format(value, SensorKind.Temperature, "°C", definition.Decimals, settings.Temperature), "°C",
            chosen.Status, "设备未提供独立 GPU 温度传感器，此为 CPU 封装温度代理。",
            $"CPU 封装温度代理 · {index.NameOf(chosen)} · {chosen.Name}",
            Severity(definition, value), chosen.SampledAt);
    }

    private static MetricValue EvaluateUptime(MetricDefinition definition, AppSettings settings)
    {
        var seconds = Environment.TickCount64 / 1000d;
        return new(definition, definition.Label, definition.ShortLabel, seconds,
            MetricFormatter.Format(seconds, SensorKind.TimeSpan, "s", 0, settings.Temperature), "s",
            ReadingStatus.Available, null, "Windows", MetricSeverity.Normal, DateTimeOffset.UtcNow);
    }

    private static MetricValue EvaluateSelector(PowerSnapshot sample, MetricDefinition definition,
        HardwareIndex index, AppSettings settings)
    {
        var selector = definition.Selector;
        if (selector is null) return Missing(definition, "指标没有配置传感器选择器。", "LibreHardwareMonitor", settings);
        var candidates = SelectCandidates(sample, index, selector);
        if (candidates.Count == 0) {
            var known = SelectCandidates(sample, index, selector, requireAvailable: false);
            if (known.FirstOrDefault(sensor => sensor.Status == ReadingStatus.Stale) is { } stale)
                return Missing(definition, stale.Reason ?? "传感器超过刷新时间。", SourceOf(index, stale), settings, ReadingStatus.Stale);
            var expected = selector.Names is { Length: > 0 } ? $"（{string.Join(" / ", selector.Names)}）" : "";
            return Missing(definition, $"没有可用的{definition.Label}传感器{expected}。", "LibreHardwareMonitor", settings);
        }
        var chosen = candidates[0];
        double value;
        switch (selector.Aggregation) {
            case SensorAggregation.Max:
                chosen = candidates.OrderByDescending(item => item.Value).First();
                value = chosen.Value!.Value;
                break;
            case SensorAggregation.Min:
                chosen = candidates.OrderBy(item => item.Value).First();
                value = chosen.Value!.Value;
                break;
            case SensorAggregation.Average:
                value = candidates.Average(item => item.Value!.Value);
                break;
            case SensorAggregation.Sum:
                value = candidates.Sum(item => item.Value!.Value);
                break;
            default:
                value = chosen.Value!.Value;
                break;
        }
        if (!double.IsFinite(value)) return Missing(definition, "传感器返回无效值。", "LibreHardwareMonitor", settings);
        var source = (selector.Aggregation is SensorAggregation.Average or SensorAggregation.Sum) && candidates.Count > 1
            ? $"LibreHardwareMonitor · {candidates.Count} 个传感器"
            : SourceOf(index, chosen);
        var text = MetricFormatter.Format(value, definition.Kind, chosen.Unit, definition.Decimals, settings.Temperature);
        return new(definition, definition.Label, definition.ShortLabel, value, text, chosen.Unit,
            chosen.Status, chosen.Reason, source, Severity(definition, value), chosen.SampledAt);
    }

    private static List<SensorReading> SelectCandidates(PowerSnapshot sample, HardwareIndex index, SensorSelector selector,
        bool requireAvailable = true)
    {
        IEnumerable<SensorReading> filtered = (sample.Sensors ?? []).Where(sensor => sensor.Kind == selector.Kind &&
            (!requireAvailable || (sensor.Status == ReadingStatus.Available && sensor.Value is { } value && double.IsFinite(value))));
        filtered = selector.Hardware switch {
            HardwareFilter.Any => filtered,
            HardwareFilter.Cpu => filtered.Where(sensor => index.RoleOf(sensor) == HardwareRole.Cpu),
            HardwareFilter.Motherboard => filtered.Where(sensor => index.RoleOf(sensor) == HardwareRole.Motherboard),
            HardwareFilter.Memory => filtered.Where(sensor => index.RoleOf(sensor) == HardwareRole.Memory),
            HardwareFilter.Storage => filtered.Where(sensor => index.RoleOf(sensor) == HardwareRole.Storage),
            HardwareFilter.Network => filtered.Where(sensor => index.RoleOf(sensor) == HardwareRole.Network),
            HardwareFilter.Battery => filtered.Where(sensor => index.RoleOf(sensor) == HardwareRole.Battery),
            HardwareFilter.Psu => filtered.Where(sensor => index.RoleOf(sensor) == HardwareRole.Psu),
            HardwareFilter.GpuIntegrated => filtered.Where(sensor => index.RoleOf(sensor) == HardwareRole.GpuIntegrated),
            HardwareFilter.GpuDiscrete => filtered.Where(sensor => index.RoleOf(sensor) == HardwareRole.GpuDiscrete),
            HardwareFilter.AnyGpu => filtered.Where(sensor => index.RoleOf(sensor) is HardwareRole.GpuIntegrated or HardwareRole.GpuDiscrete),
            HardwareFilter.PrimaryGpu => PrimaryGpuCandidates(sample, index, filtered),
            _ => filtered,
        };
        if (selector.HardwareNameContains is { Length: > 0 } name) {
            var named = filtered.Where(sensor => index.NameOf(sensor).Contains(name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (named.Length > 0) filtered = named;
        }
        if (selector.Names is { Length: > 0 } names) {
            var named = new List<SensorReading>();
            foreach (var candidate in names) {
                var matches = filtered.Where(sensor => string.Equals(sensor.Name, candidate, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length == 0) continue;
                named.AddRange(matches);
                break;
            }
            if (named.Count > 0) filtered = named;
            else if (selector.RequireNameMatch) return [];
        }
        var exactNameMatch = selector.Names is { Length: > 0 } && filtered.Count() > 0 &&
            selector.Names.Any(name => filtered.Any(sensor => string.Equals(sensor.Name, name, StringComparison.OrdinalIgnoreCase)));
        if (!exactNameMatch && selector.ExcludeNames is { Length: > 0 } exclusions)
            filtered = filtered.Where(sensor => !exclusions.Any(exclusion => sensor.Name.Contains(exclusion, StringComparison.OrdinalIgnoreCase)));
        return filtered.ToList();
    }

    private static IEnumerable<SensorReading> PrimaryGpuCandidates(PowerSnapshot sample, HardwareIndex index, IEnumerable<SensorReading> sensors)
    {
        var primary = PrimaryGpuId(sample, index);
        if (primary is not null) return sensors.Where(sensor => sensor.HardwareId == primary);
        var all = sensors.ToArray();
        var discrete = all.Where(sensor => index.RoleOf(sensor) == HardwareRole.GpuDiscrete).ToArray();
        return discrete.Length > 0 ? discrete : all.Where(sensor =>
            index.RoleOf(sensor) is HardwareRole.GpuIntegrated or HardwareRole.GpuDiscrete);
    }

    private static string? PrimaryGpuId(PowerSnapshot sample, HardwareIndex index)
    {
        if (!string.IsNullOrWhiteSpace(sample.PrimaryGpuHardwareId)) return sample.PrimaryGpuHardwareId;
        var gpus = index.All.Where(hardware => hardware.IsGpu).ToArray();
        return gpus.FirstOrDefault(hardware => hardware.Role == HardwareRole.GpuDiscrete)?.Id ?? gpus.FirstOrDefault()?.Id;
    }

    private static SensorReading? FindSensor(PowerSnapshot sample, HardwareIndex index, HardwareFilter hardware,
        SensorKind kind, string[] names, bool requireName)
    {
        var selector = new SensorSelector(hardware, kind, names, SensorAggregation.Max, RequireNameMatch: requireName);
        return SelectCandidates(sample, index, selector).FirstOrDefault();
    }

    private static MetricValue FromPower(MetricDefinition definition, string label, string shortLabel,
        PowerReading reading, AppSettings settings)
    {
        var fresh = reading;
        var available = TotalPowerAccounting.IsUsable(fresh);
        var value = available ? fresh.Watts : null;
        var text = available
            ? MetricFormatter.Format(value, SensorKind.Power, "W", definition.Decimals, settings.Temperature)
            : "— W";
        if (available && TotalPowerAccounting.IsEstimate(fresh)) text = "≈" + text;
        return new(definition, label, shortLabel, value, text, "W", fresh.Status, fresh.Reason,
            fresh.Source, MetricSeverity.Normal, fresh.SampledAt);
    }

    private static MetricValue Missing(MetricDefinition definition, string reason, string source, AppSettings settings,
        ReadingStatus status = ReadingStatus.Unavailable)
    {
        var text = definition.Kind == SensorKind.Power ? "— W" : "—";
        return new(definition, definition.Label, definition.ShortLabel, null, text, definition.Unit,
            status, reason, source, MetricSeverity.Normal, null);
    }

    private static MetricValue EvaluateRaw(PowerSnapshot sample, SensorReading sensor, HardwareIndex index, AppSettings settings)
    {
        var definition = new MetricDefinition(MetricCatalog.RawId(sensor.Id), sensor.Name, ShortSensorLabel(sensor.Name),
            MetricGroup.Raw, sensor.Kind, sensor.Unit, DecimalsFor(sensor.Kind), "原始传感器", MetricSource.Sensor);
        var value = sensor.Status == ReadingStatus.Available ? sensor.Value : null;
        var text = MetricFormatter.Format(value, sensor.Kind, sensor.Unit, definition.Decimals, settings.Temperature);
        return new(definition, definition.Label, definition.ShortLabel, value, text, sensor.Unit,
            sensor.Status, sensor.Reason, SourceOf(index, sensor), MetricSeverity.Normal, sensor.SampledAt);
    }

    private static string SourceOf(HardwareIndex index, SensorReading sensor) =>
        $"LibreHardwareMonitor · {index.NameOf(sensor)} · {sensor.Name}";

    private static MetricSeverity Severity(MetricDefinition definition, double value)
    {
        if (definition.Thresholds is not { } thresholds) return MetricSeverity.Normal;
        if (value >= thresholds.CriticalAt) return MetricSeverity.Critical;
        if (value >= thresholds.WarningAt) return MetricSeverity.Warning;
        return MetricSeverity.Normal;
    }

    private static string ShortSensorLabel(string name)
    {
        var cleaned = name.Replace("D3D ", "", StringComparison.OrdinalIgnoreCase).Trim();
        return cleaned.Length <= 14 ? cleaned : cleaned[..14] + "…";
    }

    private static int DecimalsFor(SensorKind kind) => kind switch {
        SensorKind.Temperature or SensorKind.Power or SensorKind.Data or SensorKind.Throughput or SensorKind.Energy => 1,
        SensorKind.Voltage or SensorKind.Current => 2,
        SensorKind.Clock or SensorKind.Fan or SensorKind.Load or SensorKind.Level or SensorKind.Control or
            SensorKind.TimeSpan or SensorKind.Frequency or SensorKind.Humidity => 0,
        _ => 1,
    };

    private sealed class HardwareIndex
    {
        private readonly Dictionary<string, HardwareInfo> _byId = new(StringComparer.Ordinal);
        public IReadOnlyList<HardwareInfo> All { get; }

        public HardwareIndex(PowerSnapshot sample)
        {
            var all = new List<HardwareInfo>();
            foreach (var hardware in sample.Hardware ?? []) {
                if (string.IsNullOrEmpty(hardware.Id) || _byId.ContainsKey(hardware.Id)) continue;
                _byId[hardware.Id] = hardware;
                all.Add(hardware);
            }
            foreach (var sensor in sample.Sensors ?? []) {
                if (_byId.ContainsKey(sensor.HardwareId)) continue;
                var hardware = new HardwareInfo(sensor.HardwareId, sensor.HardwareId, HardwareRoleResolver.FromId(sensor.HardwareId));
                _byId[hardware.Id] = hardware;
                all.Add(hardware);
            }
            All = all;
        }

        public HardwareInfo For(SensorReading sensor) =>
            _byId.TryGetValue(sensor.HardwareId, out var hardware)
                ? hardware
                : new HardwareInfo(sensor.HardwareId, sensor.HardwareId, HardwareRoleResolver.FromId(sensor.HardwareId));

        public HardwareRole RoleOf(SensorReading sensor) => For(sensor).Role;
        public string NameOf(SensorReading sensor) => For(sensor).Name;
    }
}

public static class HardwareRoleResolver
{
    public static HardwareRole FromId(string id)
    {
        if (id.StartsWith("/gpu-intel-integrated/", StringComparison.Ordinal)) return HardwareRole.GpuIntegrated;
        if (id.StartsWith("/gpu-intel/", StringComparison.Ordinal) ||
            id.StartsWith("/gpu-nvidia/", StringComparison.Ordinal) ||
            id.StartsWith("/gpu-amd/", StringComparison.Ordinal)) return HardwareRole.GpuDiscrete;
        if (id.StartsWith("/intelcpu/", StringComparison.Ordinal) ||
            id.StartsWith("/amdcpu/", StringComparison.Ordinal)) return HardwareRole.Cpu;
        if (id.StartsWith("/motherboard", StringComparison.Ordinal) ||
            id.StartsWith("/lpc", StringComparison.Ordinal) ||
            id.StartsWith("/ec", StringComparison.Ordinal)) return HardwareRole.Motherboard;
        if (id.StartsWith("/memory", StringComparison.Ordinal) ||
            id.StartsWith("/ram", StringComparison.Ordinal) ||
            id.StartsWith("/vram", StringComparison.Ordinal)) return HardwareRole.Memory;
        if (id.StartsWith("/hdd", StringComparison.Ordinal) ||
            id.StartsWith("/nvme", StringComparison.Ordinal) ||
            id.StartsWith("/ssd", StringComparison.Ordinal) ||
            id.StartsWith("/storage", StringComparison.Ordinal)) return HardwareRole.Storage;
        if (id.StartsWith("/nic", StringComparison.Ordinal) || id.StartsWith("/network", StringComparison.Ordinal)) return HardwareRole.Network;
        if (id.StartsWith("/battery", StringComparison.Ordinal)) return HardwareRole.Battery;
        if (id.StartsWith("/psu", StringComparison.Ordinal)) return HardwareRole.Psu;
        return HardwareRole.Other;
    }
}
