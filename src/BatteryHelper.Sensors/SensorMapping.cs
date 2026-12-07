using BatteryHelper.Core;
using LibreHardwareMonitor.Hardware;

namespace BatteryHelper.Sensors;

internal static class SensorMapping
{
    public static HardwareRole Role(HardwareType type, string identifier) => type switch {
        HardwareType.Cpu => HardwareRole.Cpu,
        HardwareType.GpuNvidia or HardwareType.GpuAmd => HardwareRole.GpuDiscrete,
        HardwareType.GpuIntel => identifier.StartsWith("/gpu-intel-integrated/", StringComparison.Ordinal)
            ? HardwareRole.GpuIntegrated
            : HardwareRole.GpuDiscrete,
        HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => HardwareRole.Motherboard,
        HardwareType.Memory => HardwareRole.Memory,
        HardwareType.Storage => HardwareRole.Storage,
        HardwareType.Network => HardwareRole.Network,
        HardwareType.Battery => HardwareRole.Battery,
        HardwareType.Psu or HardwareType.PowerMonitor => HardwareRole.Psu,
        _ => HardwareRole.Other,
    };

    public static SensorKind Kind(SensorType type) => type switch {
        SensorType.Voltage => SensorKind.Voltage,
        SensorType.Current => SensorKind.Current,
        SensorType.Power => SensorKind.Power,
        SensorType.Clock => SensorKind.Clock,
        SensorType.Temperature => SensorKind.Temperature,
        SensorType.Load => SensorKind.Load,
        SensorType.Frequency => SensorKind.Frequency,
        SensorType.Fan => SensorKind.Fan,
        SensorType.Flow => SensorKind.Flow,
        SensorType.Control => SensorKind.Control,
        SensorType.Level => SensorKind.Level,
        SensorType.Factor => SensorKind.Factor,
        SensorType.Data => SensorKind.Data,
        SensorType.Throughput => SensorKind.Throughput,
        SensorType.TimeSpan => SensorKind.TimeSpan,
        SensorType.Timing => SensorKind.Timing,
        SensorType.Energy => SensorKind.Energy,
        SensorType.Noise => SensorKind.Noise,
        SensorType.Conductivity => SensorKind.Conductivity,
        SensorType.Humidity => SensorKind.Humidity,
        _ => SensorKind.Other,
    };

    public static string Unit(SensorKind kind) => kind switch {
        SensorKind.Voltage => "V",
        SensorKind.Current => "A",
        SensorKind.Power => "W",
        SensorKind.Clock => "MHz",
        SensorKind.Temperature => "°C",
        SensorKind.Load or SensorKind.Level or SensorKind.Control or SensorKind.Humidity => "%",
        SensorKind.Frequency => "Hz",
        SensorKind.Fan => "RPM",
        SensorKind.Flow => "L/h",
        SensorKind.Factor => "",
        SensorKind.Data => "B",
        SensorKind.Throughput => "B/s",
        SensorKind.TimeSpan => "s",
        SensorKind.Timing => "ns",
        SensorKind.Energy => "mWh",
        SensorKind.Noise => "dBA",
        SensorKind.Conductivity => "µS/cm",
        _ => "",
    };

    public static bool IsPlausible(SensorKind kind, double value)
    {
        if (!double.IsFinite(value)) return false;
        return kind switch {
            SensorKind.Temperature => value is >= -40 and <= 150,
            SensorKind.Load or SensorKind.Level or SensorKind.Control or SensorKind.Humidity => value is >= -1 and <= 1000,
            SensorKind.Fan => value is >= -1 and <= 30000,
            SensorKind.Power => value is >= -1 and <= 10000,
            SensorKind.Voltage => value is >= -1 and <= 100,
            SensorKind.Current => value is >= -1000 and <= 1000,
            SensorKind.Clock => value is >= 0 and <= 30000,
            SensorKind.Data or SensorKind.Throughput or SensorKind.TimeSpan or SensorKind.Energy => value >= -1,
            _ => true,
        };
    }

    public static int Priority(SensorKind kind) => kind switch {
        SensorKind.Power => 0,
        SensorKind.Temperature => 1,
        SensorKind.Load => 2,
        SensorKind.Fan => 3,
        SensorKind.Voltage => 4,
        SensorKind.Clock => 5,
        SensorKind.Level => 6,
        SensorKind.Data => 7,
        SensorKind.Throughput => 8,
        SensorKind.TimeSpan => 9,
        SensorKind.Energy => 10,
        _ => 11,
    };
}
