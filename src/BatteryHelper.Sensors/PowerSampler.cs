using BatteryHelper.Core;

namespace BatteryHelper.Sensors;

public sealed class PowerSampler : IDisposable
{
    private readonly WindowsBatteryProvider _battery = new();
    private readonly HardwarePowerProvider _hardware;
    public event Action? Changed { add => _battery.Changed += value; remove => _battery.Changed -= value; }
    public IReadOnlyList<string> Notes => _hardware.InitializationNotes;

    public PowerSampler(Action<string>? log = null) => _hardware = new HardwarePowerProvider(log);

    public PowerSnapshot Read()
    {
        var now = DateTimeOffset.UtcNow;
        var battery = _battery.Read(now);
        var hardware = _hardware.Read(now);
        return new(now, battery.Presence, battery.Supply, battery.ExternalPower, battery.Percent,
            battery.Power, hardware.Input, hardware.Cpu, hardware.Gpu, battery.Reason,
            hardware.Package, hardware.Integrated, hardware.GpuIsIntegrated, hardware.PrimaryGpuHardwareId,
            hardware.Hardware, hardware.Sensors, Protocol.SchemaVersion);
    }

    public void Dispose() { _battery.Dispose(); _hardware.Dispose(); }
}
