using BatteryHelper.Core;

namespace BatteryHelper.Tests;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);

    public static PowerReading Power(double watts, DateTimeOffset? at = null) =>
        PowerReading.Measured(watts, "test", "test", at ?? Now);

    public static PowerReading Missing(string reason = "unavailable") =>
        PowerReading.Missing("test", "test", reason, Now);

    public static HardwareInfo[] Hardware() => [
        new("/intelcpu/0", "Test CPU", HardwareRole.Cpu),
        new("/gpu-intel-integrated/0", "Test iGPU", HardwareRole.GpuIntegrated),
        new("/gpu-nvidia/0", "Test dGPU", HardwareRole.GpuDiscrete),
        new("/motherboard/0", "Test Board", HardwareRole.Motherboard),
        new("/lpc/nct", "Test SuperIO", HardwareRole.Motherboard, "/motherboard/0"),
        new("/memory/0", "Total Memory", HardwareRole.Memory),
        new("/memory/1", "Virtual Memory", HardwareRole.Memory),
        new("/nvme/0", "Test NVMe", HardwareRole.Storage),
        new("/nic/0", "Test NIC", HardwareRole.Network),
        new("/battery/0", "Test Battery", HardwareRole.Battery),
    ];

    public static SensorReading Sensor(string hardwareId, string name, SensorKind kind, string unit,
        double? value, string? id = null, DateTimeOffset? at = null) =>
        new(id ?? $"{hardwareId}/{kind}/{name}", hardwareId, name, kind, unit, value, at ?? Now,
            value is null ? ReadingStatus.Unavailable : ReadingStatus.Available);

    public static PowerSnapshot Snapshot(SupplyState supply = SupplyState.Charging, bool? gpuIntegrated = false,
        double cpu = 20, double gpu = 8, double battery = 10, double? input = null, SensorReading[]? sensors = null,
        DateTimeOffset? at = null)
    {
        var now = at ?? Now;
        var package = cpu + (gpuIntegrated == true ? gpu : 0);
        return new PowerSnapshot(now, BatteryPresence.Present, supply, supply != SupplyState.Discharging,
            55, PowerReading.Measured(battery, "test battery", "test", now),
            input is { } watts ? PowerReading.Measured(watts, "test input", "test", now) : Missing("no input"),
            PowerReading.Measured(cpu, "test cpu", "test", now),
            PowerReading.Measured(gpu, "test gpu", "test", now),
            CpuPackagePower: PowerReading.Measured(package, "test package", "test", now),
            IntegratedGpuPower: gpuIntegrated == true ? PowerReading.Measured(gpu, "test igpu", "test", now) : Missing("no igpu"),
            GpuIsIntegrated: gpuIntegrated,
            PrimaryGpuHardwareId: gpuIntegrated == true ? "/gpu-intel-integrated/0" : "/gpu-nvidia/0",
            Hardware: Hardware(), Sensors: sensors ?? [], SchemaVersion: Protocol.SchemaVersion,
            Overhead: PlatformOverhead.None);
    }

    public static SensorReading[] CommonSensors() => [
        Sensor("/intelcpu/0", "CPU Package", SensorKind.Temperature, "°C", 60),
        Sensor("/intelcpu/0", "CPU Core #1", SensorKind.Temperature, "°C", 63),
        Sensor("/intelcpu/0", "CPU Core #2", SensorKind.Temperature, "°C", 58),
        Sensor("/intelcpu/0", "CPU Total", SensorKind.Load, "%", 23),
        Sensor("/intelcpu/0", "CPU Core #1", SensorKind.Load, "%", 40),
        Sensor("/intelcpu/0", "CPU Core #1", SensorKind.Clock, "MHz", 4200),
        Sensor("/intelcpu/0", "Bus Speed", SensorKind.Clock, "MHz", 100),
        Sensor("/intelcpu/0", "CPU Core", SensorKind.Voltage, "V", 1.02),
        Sensor("/gpu-intel-integrated/0", "GPU Core", SensorKind.Temperature, "°C", 45),
        Sensor("/gpu-intel-integrated/0", "GPU Core", SensorKind.Load, "%", 12),
        Sensor("/gpu-nvidia/0", "GPU Core", SensorKind.Temperature, "°C", 55),
        Sensor("/gpu-nvidia/0", "GPU Hot Spot", SensorKind.Temperature, "°C", 65),
        Sensor("/gpu-nvidia/0", "GPU Core", SensorKind.Load, "%", 78),
        Sensor("/gpu-nvidia/0", "GPU Memory", SensorKind.Load, "%", 34),
        Sensor("/gpu-nvidia/0", "GPU Core", SensorKind.Clock, "MHz", 1800),
        Sensor("/gpu-nvidia/0", "GPU Package", SensorKind.Power, "W", 80),
        Sensor("/gpu-nvidia/0", "GPU Memory Used", SensorKind.Data, "B", 2d * 1024 * 1024 * 1024),
        Sensor("/memory/0", "Memory", SensorKind.Load, "%", 42),
        Sensor("/memory/1", "Memory", SensorKind.Load, "%", 80),
        Sensor("/memory/0", "Memory Used", SensorKind.Data, "B", 12d * 1024 * 1024 * 1024),
        Sensor("/memory/0", "Memory Available", SensorKind.Data, "B", 18d * 1024 * 1024 * 1024),
        Sensor("/nvme/0", "Temperature", SensorKind.Temperature, "°C", 48),
        Sensor("/nvme/0", "Temperature", SensorKind.Temperature, "°C", 55, "/nvme/0/temperature/1"),
        Sensor("/nvme/0", "Total Activity", SensorKind.Load, "%", 7),
        Sensor("/nvme/0", "Read Rate", SensorKind.Throughput, "B/s", 1024d * 1024),
        Sensor("/nic/0", "Download Speed", SensorKind.Throughput, "B/s", 2d * 1024 * 1024),
        Sensor("/nic/0", "Upload Speed", SensorKind.Throughput, "B/s", 512d * 1024),
        Sensor("/battery/0", "Voltage", SensorKind.Voltage, "V", 12.4),
        Sensor("/battery/0", "Battery Temperature", SensorKind.Temperature, "°C", 31),
        Sensor("/battery/0", "Fully-Charged Capacity", SensorKind.Energy, "mWh", 50000),
        Sensor("/battery/0", "Designed Capacity", SensorKind.Energy, "mWh", 60000),
        Sensor("/lpc/nct", "CPU Fan", SensorKind.Fan, "RPM", 2800),
        Sensor("/lpc/nct", "System Fan", SensorKind.Fan, "RPM", 1800),
        Sensor("/lpc/nct", "System", SensorKind.Temperature, "°C", 42),
    ];
}
