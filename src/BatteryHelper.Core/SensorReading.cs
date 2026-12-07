namespace BatteryHelper.Core;

public enum HardwareRole
{
    Cpu,
    GpuIntegrated,
    GpuDiscrete,
    Motherboard,
    Memory,
    Storage,
    Network,
    Battery,
    Psu,
    Other,
}

public enum SensorKind
{
    Voltage,
    Current,
    Power,
    Clock,
    Temperature,
    Load,
    Frequency,
    Fan,
    Flow,
    Control,
    Level,
    Factor,
    Data,
    Throughput,
    TimeSpan,
    Timing,
    Energy,
    Noise,
    Conductivity,
    Humidity,
    Other,
}

public sealed record HardwareInfo(string Id, string Name, HardwareRole Role, string? ParentId = null)
{
    public bool IsGpu => Role is HardwareRole.GpuIntegrated or HardwareRole.GpuDiscrete;
}

/// <summary>One reading from a hardware sensor, sampled by the collection service.</summary>
public sealed record SensorReading(
    string Id,
    string HardwareId,
    string Name,
    SensorKind Kind,
    string Unit,
    double? Value,
    DateTimeOffset SampledAt,
    ReadingStatus Status,
    string? Reason = null)
{
    public static SensorReading Missing(string id, string hardwareId, string name, SensorKind kind,
        string unit, string reason, DateTimeOffset now) =>
        new(id, hardwareId, name, kind, unit, null, now, ReadingStatus.Unavailable, reason);

    public SensorReading Fresh(DateTimeOffset now, TimeSpan staleAfter)
    {
        if (Status != ReadingStatus.Available) return this;
        if (Value is not { } value || !double.IsFinite(value))
            return this with { Value = null, Status = ReadingStatus.Unavailable, Reason = Reason ?? "传感器返回无效值。" };
        if (now - SampledAt > staleAfter)
            return this with { Value = null, Status = ReadingStatus.Stale, Reason = $"超过 {staleAfter.TotalSeconds:F0} 秒未更新。" };
        return this;
    }
}
