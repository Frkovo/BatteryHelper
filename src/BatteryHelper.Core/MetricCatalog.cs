namespace BatteryHelper.Core;

public enum MetricGroup { Power, Temperature, Load, Clock, Fan, Voltage, Battery, Memory, Network, Storage, System, Raw }
public enum MetricSeverity { Normal, Warning, Critical }
public enum HardwareFilter { Any, Cpu, PrimaryGpu, AnyGpu, GpuIntegrated, GpuDiscrete, Motherboard, Memory, Storage, Network, Battery, Psu }
public enum SensorAggregation { First, Max, Min, Average, Sum }
public enum MetricSource
{
    Sensor,
    PowerSupply,
    PowerTotal,
    PowerInput,
    PowerCpu,
    PowerCpuPackage,
    PowerCpuIntegrated,
    PowerGpu,
    PowerCpuGpu,
    PowerBattery,
    PowerBatteryCharge,
    PowerBatteryDischarge,
    PowerPsuInput,
    BatteryPercent,
    BatteryHealth,
    GpuTemperatureProxy,
    SystemUptime,
}

public sealed record MetricSeverityThresholds(double WarningAt, double CriticalAt);

public sealed record SensorSelector(HardwareFilter Hardware, SensorKind Kind,
    string[]? Names = null, SensorAggregation Aggregation = SensorAggregation.First,
    string[]? ExcludeNames = null, bool RequireNameMatch = false, string? HardwareNameContains = null);

public sealed record MetricDefinition(string Id, string Label, string ShortLabel, MetricGroup Group,
    SensorKind Kind, string Unit, int Decimals, string Description,
    MetricSource Source = MetricSource.Sensor, SensorSelector? Selector = null,
    MetricSeverityThresholds? Thresholds = null);

public static class MetricIds
{
    public const string PowerSupply = "power.supply";
    public const string PowerTotal = "power.total";
    public const string PowerInput = "power.input";
    public const string PowerCpu = "power.cpu";
    public const string PowerCpuPackage = "power.cpu.package";
    public const string PowerCpuIntegrated = "power.cpu.igpu";
    public const string PowerGpu = "power.gpu";
    public const string PowerCpuGpu = "power.cpu_gpu";
    public const string PowerBattery = "power.battery";
    public const string PowerBatteryCharge = "power.battery.charge";
    public const string PowerBatteryDischarge = "power.battery.discharge";
    public const string PowerPsu = "power.psu";
    public const string TempCpu = "temp.cpu";
    public const string TempCpuMax = "temp.cpu.max";
    public const string TempCpuAverage = "temp.cpu.avg";
    public const string TempGpu = "temp.gpu";
    public const string TempGpuProxy = "temp.gpu.proxy";
    public const string TempGpuHotspot = "temp.gpu.hotspot";
    public const string TempGpuMemory = "temp.gpu.memory";
    public const string TempMemory = "temp.memory";
    public const string TempStorage = "temp.storage";
    public const string TempMotherboard = "temp.motherboard";
    public const string TempBattery = "temp.battery";
    public const string LoadCpu = "load.cpu";
    public const string LoadCpuMax = "load.cpu.max";
    public const string LoadGpu = "load.gpu";
    public const string LoadGpuMemory = "load.gpu.memory";
    public const string LoadMemory = "load.memory";
    public const string LoadStorage = "load.storage";
    public const string LoadNetwork = "load.network";
    public const string ClockCpu = "clock.cpu";
    public const string ClockCpuBus = "clock.cpu.bus";
    public const string ClockGpu = "clock.gpu";
    public const string ClockGpuMemory = "clock.gpu.memory";
    public const string ClockMemory = "clock.memory";
    public const string FanCpu = "fan.cpu";
    public const string FanGpu = "fan.gpu";
    public const string FanSystem = "fan.system";
    public const string FanMax = "fan.max";
    public const string VoltageCpu = "volt.cpu";
    public const string VoltageGpu = "volt.gpu";
    public const string VoltageBattery = "volt.battery";
    public const string VoltageMemory = "volt.memory";
    public const string BatteryPercent = "battery.percent";
    public const string BatteryHealth = "battery.health";
    public const string BatteryRuntime = "battery.runtime";
    public const string MemoryUsed = "memory.used";
    public const string MemoryAvailable = "memory.available";
    public const string GpuMemoryUsed = "gpu.memory.used";
    public const string NetworkDown = "net.down";
    public const string NetworkUp = "net.up";
    public const string StorageRead = "storage.read";
    public const string StorageWrite = "storage.write";
    public const string SystemUptime = "system.uptime";
    public const string RawPrefix = "sensor:";
}

public static class MetricCatalog
{
    private static readonly string[] CpuPackageNames = ["CPU Package", "Package"];
    private static readonly string[] CpuMaxNames = ["Core Max"];
    private static readonly string[] CpuAverageNames = ["Core Average"];
    private static readonly string[] CpuClockExclusions = ["Bus Speed"];
    private static readonly string[] GpuTemperatureExclusions = ["Hot Spot", "Hotspot", "Memory", "VR ", "SoC", "Liquid", "PLX"];

    public static IReadOnlyList<MetricDefinition> All { get; } = [
        // Power -------------------------------------------------------------
        new(MetricIds.PowerSupply, "供电", "供电", MetricGroup.Power, SensorKind.Power, "W", 1,
            "放电时显示电池放电（整机实测）；充电时显示充电功率；接电但不充电时显示整机功耗估算。", MetricSource.PowerSupply),
        new(MetricIds.PowerTotal, "整机功耗", "整机", MetricGroup.Power, SensorKind.Power, "W", 1,
            "机器自身消耗（不含电池充电）。放电时为电池实测；接电时 = 处理器 + 独显 + 其他部件，其他部件按本机放电数据自动校准。", MetricSource.PowerTotal),
        new(MetricIds.PowerInput, "整机输入", "输入", MetricGroup.Power, SensorKind.Power, "W", 1,
            "适配器输入功率 = 整机功耗 + 电池充电；没有输入传感器时为估算，放电时不可用。", MetricSource.PowerInput),
        new(MetricIds.PowerCpu, "CPU 功率", "CPU", MetricGroup.Power, SensorKind.Power, "W", 1,
            "CPU 功率；Intel 平台已扣除同一封装的核显域，核显单独计入 GPU。", MetricSource.PowerCpu),
        new(MetricIds.PowerCpuPackage, "CPU 封装", "封装", MetricGroup.Power, SensorKind.Power, "W", 1,
            "CPU 原始封装功率，不做扣除。", MetricSource.PowerCpuPackage),
        new(MetricIds.PowerCpuIntegrated, "核显功率", "核显", MetricGroup.Power, SensorKind.Power, "W", 1,
            "同一 CPU 封装的核显域（RAPL PP1）。", MetricSource.PowerCpuIntegrated),
        new(MetricIds.PowerGpu, "GPU 功率", "GPU", MetricGroup.Power, SensorKind.Power, "W", 1,
            "当前主 GPU 的功率；独显优先，否则为核显。", MetricSource.PowerGpu),
        new(MetricIds.PowerCpuGpu, "CPU+GPU", "合计", MetricGroup.Power, SensorKind.Power, "W", 1,
            "处理器封装（含核显）加独显功率；核显只计一次。", MetricSource.PowerCpuGpu),
        new(MetricIds.PowerBattery, "电池功率", "电池", MetricGroup.Power, SensorKind.Power, "W", 1,
            "电池自身充电或放电功率。", MetricSource.PowerBattery),
        new(MetricIds.PowerBatteryCharge, "充电功率", "充电", MetricGroup.Power, SensorKind.Power, "W", 1,
            "电池当前充电功率；未充电时不可用。", MetricSource.PowerBatteryCharge),
        new(MetricIds.PowerBatteryDischarge, "放电功率", "放电", MetricGroup.Power, SensorKind.Power, "W", 1,
            "电池当前放电功率；未放电时不可用。", MetricSource.PowerBatteryDischarge),
        new(MetricIds.PowerPsu, "电源输入", "电源", MetricGroup.Power, SensorKind.Power, "W", 1,
            "电源或功率计提供的整机输入传感器原值。", MetricSource.PowerPsuInput),

        // Temperature -------------------------------------------------------
        new(MetricIds.TempCpu, "CPU 温度", "CPU", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "优先 CPU Package，其次 Core Max / Core Average，最后取最高核心。",
            Selector: new(HardwareFilter.Cpu, SensorKind.Temperature, CpuPackageNames, SensorAggregation.Max,
                ["Distance to TjMax", "CPU Package", "Core Max", "Core Average"]),
            Thresholds: new(85, 95)),
        new(MetricIds.TempCpuMax, "CPU 最高核心", "核心最高", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "全部 CPU 核心中的最高温度。",
            Selector: new(HardwareFilter.Cpu, SensorKind.Temperature, CpuMaxNames, SensorAggregation.Max,
                ["CPU Package", "Core Average", "Distance to TjMax"], false),
            Thresholds: new(85, 95)),
        new(MetricIds.TempCpuAverage, "CPU 平均核心", "核心平均", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "全部 CPU 核心温度平均值。",
            Selector: new(HardwareFilter.Cpu, SensorKind.Temperature, CpuAverageNames, SensorAggregation.Average,
                ["CPU Package", "Core Max", "Distance to TjMax"], false),
            Thresholds: new(85, 95)),
        new(MetricIds.TempGpu, "GPU 温度", "GPU", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "主 GPU 的核心温度。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Temperature, ["GPU Core"], SensorAggregation.Max,
                GpuTemperatureExclusions, false),
            Thresholds: new(80, 90)),
        new(MetricIds.TempGpuProxy, "GPU 温度（封装）", "GPU(封)", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "设备没有独立 GPU 温度传感器时，使用 CPU 封装温度近似；明确标记为代理值。",
            MetricSource.GpuTemperatureProxy, Thresholds: new(80, 90)),
        new(MetricIds.TempGpuHotspot, "GPU 热点", "热点", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "主 GPU 的热点温度；只有驱动提供时才可用。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Temperature, ["GPU Hot Spot", "GPU Hotspot"],
                SensorAggregation.Max, RequireNameMatch: true),
            Thresholds: new(90, 100)),
        new(MetricIds.TempGpuMemory, "显存温度", "显存", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "主 GPU 的显存温度。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Temperature,
                ["GPU Memory", "GPU Memory Junction", "GPU Memory #1"], SensorAggregation.Max, RequireNameMatch: true),
            Thresholds: new(90, 100)),
        new(MetricIds.TempMemory, "内存温度", "内存", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "内存条温度传感器中的最高值。",
            Selector: new(HardwareFilter.Memory, SensorKind.Temperature, null, SensorAggregation.Max),
            Thresholds: new(60, 75)),
        new(MetricIds.TempStorage, "硬盘温度", "硬盘", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "全部硬盘温度中的最高值；只使用实际温度传感器，不使用警告/临界阈值。",
            Selector: new(HardwareFilter.Storage, SensorKind.Temperature, ["Temperature"], SensorAggregation.Max,
                RequireNameMatch: true),
            Thresholds: new(60, 70)),
        new(MetricIds.TempMotherboard, "主板温度", "主板", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "主板/EC 温度传感器中的最高值。",
            Selector: new(HardwareFilter.Motherboard, SensorKind.Temperature,
                ["System", "Motherboard", "Chipset", "Temperature #1"], SensorAggregation.Max,
                ["CPU", "GPU"]),
            Thresholds: new(60, 75)),
        new(MetricIds.TempBattery, "电池温度", "电池", MetricGroup.Temperature, SensorKind.Temperature, "°C", 1,
            "电池温度。",
            Selector: new(HardwareFilter.Battery, SensorKind.Temperature, ["Battery Temperature", "Temperature"]),
            Thresholds: new(45, 55)),

        // Load --------------------------------------------------------------
        new(MetricIds.LoadCpu, "CPU 占用", "CPU", MetricGroup.Load, SensorKind.Load, "%", 0,
            "全部逻辑处理器的总占用率。",
            Selector: new(HardwareFilter.Cpu, SensorKind.Load, ["CPU Total"], SensorAggregation.First)),
        new(MetricIds.LoadCpuMax, "CPU 最高核心", "核心最高", MetricGroup.Load, SensorKind.Load, "%", 0,
            "占用最高的逻辑处理器。",
            Selector: new(HardwareFilter.Cpu, SensorKind.Load, ["CPU Core Max"], SensorAggregation.Max)),
        new(MetricIds.LoadGpu, "GPU 占用", "GPU", MetricGroup.Load, SensorKind.Load, "%", 0,
            "主 GPU 的最高引擎占用率。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Load,
                ["GPU Core", "GPU Render/Compute", "D3D 3D"], SensorAggregation.Max)),
        new(MetricIds.LoadGpuMemory, "显存占用", "显存", MetricGroup.Load, SensorKind.Load, "%", 0,
            "主 GPU 的显存占用率。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Load, ["GPU Memory"], SensorAggregation.Max)),
        new(MetricIds.LoadMemory, "内存占用", "内存", MetricGroup.Load, SensorKind.Load, "%", 0,
            "物理内存占用率。",
            Selector: new(HardwareFilter.Memory, SensorKind.Load, ["Memory"], SensorAggregation.First,
                HardwareNameContains: "Total")),
        new(MetricIds.LoadStorage, "硬盘活动", "硬盘", MetricGroup.Load, SensorKind.Load, "%", 0,
            "全部硬盘活动率中的最高值。",
            Selector: new(HardwareFilter.Storage, SensorKind.Load, ["Total Activity"], SensorAggregation.Max)),
        new(MetricIds.LoadNetwork, "网络利用率", "网络", MetricGroup.Load, SensorKind.Load, "%", 0,
            "最忙网卡的利用率。",
            Selector: new(HardwareFilter.Network, SensorKind.Load, ["Network Utilization"], SensorAggregation.Max)),

        // Clock -------------------------------------------------------------
        new(MetricIds.ClockCpu, "CPU 频率", "CPU", MetricGroup.Clock, SensorKind.Clock, "MHz", 0,
            "全部 CPU 核心中的最高频率。",
            Selector: new(HardwareFilter.Cpu, SensorKind.Clock, null, SensorAggregation.Max, CpuClockExclusions)),
        new(MetricIds.ClockCpuBus, "总线频率", "总线", MetricGroup.Clock, SensorKind.Clock, "MHz", 0,
            "CPU 总线频率。",
            Selector: new(HardwareFilter.Cpu, SensorKind.Clock, ["Bus Speed"], SensorAggregation.First)),
        new(MetricIds.ClockGpu, "GPU 频率", "GPU", MetricGroup.Clock, SensorKind.Clock, "MHz", 0,
            "主 GPU 核心频率。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Clock, ["GPU Core"], SensorAggregation.Max)),
        new(MetricIds.ClockGpuMemory, "显存频率", "显存", MetricGroup.Clock, SensorKind.Clock, "MHz", 0,
            "主 GPU 显存频率。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Clock, ["GPU Memory"], SensorAggregation.First)),
        new(MetricIds.ClockMemory, "内存频率", "内存", MetricGroup.Clock, SensorKind.Clock, "MHz", 0,
            "内存频率。",
            Selector: new(HardwareFilter.Memory, SensorKind.Clock, ["Memory"], SensorAggregation.Max)),

        // Fan ---------------------------------------------------------------
        new(MetricIds.FanCpu, "CPU 风扇", "CPU", MetricGroup.Fan, SensorKind.Fan, "RPM", 0,
            "CPU 风扇转速。",
            Selector: new(HardwareFilter.Motherboard, SensorKind.Fan, ["CPU Fan", "CPU", "Fan #1"],
                SensorAggregation.Max, ["GPU", "System", "Chassis"])),
        new(MetricIds.FanGpu, "GPU 风扇", "GPU", MetricGroup.Fan, SensorKind.Fan, "RPM", 0,
            "主 GPU 风扇转速。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Fan, ["GPU Fan", "GPU"], SensorAggregation.Max)),
        new(MetricIds.FanSystem, "系统风扇", "系统", MetricGroup.Fan, SensorKind.Fan, "RPM", 0,
            "机箱/系统风扇转速。",
            Selector: new(HardwareFilter.Motherboard, SensorKind.Fan, ["System Fan", "System", "Chassis", "Fan #2"],
                SensorAggregation.Max, ["CPU", "GPU"])),
        new(MetricIds.FanMax, "最高风扇", "风扇", MetricGroup.Fan, SensorKind.Fan, "RPM", 0,
            "全部风扇中的最高转速。",
            Selector: new(HardwareFilter.Any, SensorKind.Fan, null, SensorAggregation.Max)),

        // Voltage -----------------------------------------------------------
        new(MetricIds.VoltageCpu, "CPU 电压", "CPU", MetricGroup.Voltage, SensorKind.Voltage, "V", 2,
            "CPU 核心电压。",
            Selector: new(HardwareFilter.Cpu, SensorKind.Voltage, ["CPU Core"], SensorAggregation.First)),
        new(MetricIds.VoltageGpu, "GPU 电压", "GPU", MetricGroup.Voltage, SensorKind.Voltage, "V", 2,
            "主 GPU 核心电压。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Voltage, ["GPU Core", "GPU Core Voltage"],
                SensorAggregation.First)),
        new(MetricIds.VoltageBattery, "电池电压", "电池", MetricGroup.Voltage, SensorKind.Voltage, "V", 2,
            "电池电压。",
            Selector: new(HardwareFilter.Battery, SensorKind.Voltage, ["Voltage"], SensorAggregation.First)),
        new(MetricIds.VoltageMemory, "内存电压", "内存", MetricGroup.Voltage, SensorKind.Voltage, "V", 2,
            "内存电压。",
            Selector: new(HardwareFilter.Memory, SensorKind.Voltage, ["Memory"], SensorAggregation.First)),

        // Battery -----------------------------------------------------------
        new(MetricIds.BatteryPercent, "电量", "电量", MetricGroup.Battery, SensorKind.Level, "%", 0,
            "电池剩余电量。", MetricSource.BatteryPercent),
        new(MetricIds.BatteryHealth, "电池健康", "健康", MetricGroup.Battery, SensorKind.Level, "%", 0,
            "满充容量 / 设计容量，来自电池的容量传感器。", MetricSource.BatteryHealth),
        new(MetricIds.BatteryRuntime, "剩余时间", "剩余", MetricGroup.Battery, SensorKind.TimeSpan, "s", 0,
            "电池预计剩余时间。",
            Selector: new(HardwareFilter.Battery, SensorKind.TimeSpan, ["Remaining Time (Estimated)"],
                SensorAggregation.First, RequireNameMatch: true)),

        // Memory / GPU memory ------------------------------------------------
        new(MetricIds.MemoryUsed, "内存已用", "已用", MetricGroup.Memory, SensorKind.Data, "B", 1,
            "物理内存已用容量。",
            Selector: new(HardwareFilter.Memory, SensorKind.Data, ["Memory Used"], SensorAggregation.First,
                HardwareNameContains: "Total")),
        new(MetricIds.MemoryAvailable, "内存可用", "可用", MetricGroup.Memory, SensorKind.Data, "B", 1,
            "物理内存可用容量。",
            Selector: new(HardwareFilter.Memory, SensorKind.Data, ["Memory Available"], SensorAggregation.First,
                HardwareNameContains: "Total")),
        new(MetricIds.GpuMemoryUsed, "显存已用", "显存", MetricGroup.Memory, SensorKind.Data, "B", 1,
            "主 GPU 已用显存。",
            Selector: new(HardwareFilter.PrimaryGpu, SensorKind.Data,
                ["GPU Memory Used", "D3D Dedicated Memory Used"], SensorAggregation.First)),

        // Network / storage / system ----------------------------------------
        new(MetricIds.NetworkDown, "下载速率", "下载", MetricGroup.Network, SensorKind.Throughput, "B/s", 1,
            "最忙网卡的下载速率。",
            Selector: new(HardwareFilter.Network, SensorKind.Throughput, ["Download Speed"], SensorAggregation.Max)),
        new(MetricIds.NetworkUp, "上传速率", "上传", MetricGroup.Network, SensorKind.Throughput, "B/s", 1,
            "最忙网卡的上传速率。",
            Selector: new(HardwareFilter.Network, SensorKind.Throughput, ["Upload Speed"], SensorAggregation.Max)),
        new(MetricIds.StorageRead, "磁盘读取", "读取", MetricGroup.Storage, SensorKind.Throughput, "B/s", 1,
            "全部硬盘读取速率之和。",
            Selector: new(HardwareFilter.Storage, SensorKind.Throughput, ["Read Rate"], SensorAggregation.Sum)),
        new(MetricIds.StorageWrite, "磁盘写入", "写入", MetricGroup.Storage, SensorKind.Throughput, "B/s", 1,
            "全部硬盘写入速率之和。",
            Selector: new(HardwareFilter.Storage, SensorKind.Throughput, ["Write Rate"], SensorAggregation.Sum)),
        new(MetricIds.SystemUptime, "运行时间", "运行", MetricGroup.System, SensorKind.TimeSpan, "s", 0,
            "Windows 本次运行的持续时间。", MetricSource.SystemUptime),
    ];

    private static readonly Dictionary<string, MetricDefinition> Index =
        All.GroupBy(metric => metric.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    public static MetricDefinition? Find(string id) => Index.TryGetValue(id, out var metric) ? metric : null;
    public static string LabelOrId(string id) => Find(id)?.Label ?? (id.StartsWith(MetricIds.RawPrefix, StringComparison.Ordinal) ? "传感器" : id);
    public static string ShortLabelOrId(string id) => Find(id)?.ShortLabel ?? "传感器";
    public static bool IsRawId(string id) => id.StartsWith(MetricIds.RawPrefix, StringComparison.Ordinal);
    public static string RawId(string sensorId) => MetricIds.RawPrefix + sensorId;
}

public static class DisplayPresets
{
    public static string[] Line1(DisplayMode mode) => mode switch {
        DisplayMode.Power => [MetricIds.PowerSupply],
        DisplayMode.Temperature => [MetricIds.TempCpu],
        DisplayMode.PowerTemperature => [MetricIds.PowerTotal],
        DisplayMode.Load => [MetricIds.LoadCpu],
        _ => [],
    };

    public static string[] Line2(DisplayMode mode) => mode switch {
        DisplayMode.Power => [MetricIds.PowerCpu, MetricIds.PowerGpu],
        DisplayMode.Temperature => [MetricIds.TempGpu],
        DisplayMode.PowerTemperature => [MetricIds.TempCpu, MetricIds.TempGpu],
        DisplayMode.Load => [MetricIds.LoadGpu, MetricIds.LoadMemory],
        _ => [],
    };

    public static string Title(DisplayMode mode) => mode switch {
        DisplayMode.Power => "功率",
        DisplayMode.Temperature => "温度",
        DisplayMode.PowerTemperature => "功率 + 温度",
        DisplayMode.Load => "负载",
        _ => "自定义",
    };
}
