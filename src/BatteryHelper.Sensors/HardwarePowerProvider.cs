using BatteryHelper.Core;
using LibreHardwareMonitor.Hardware;
using System.Net.NetworkInformation;

namespace BatteryHelper.Sensors;

public sealed record HardwareSnapshot(
    PowerReading Cpu,
    PowerReading Gpu,
    PowerReading Input,
    PowerReading Package,
    PowerReading? Integrated,
    bool? GpuIsIntegrated,
    string? PrimaryGpuHardwareId,
    HardwareInfo[] Hardware,
    SensorReading[] Sensors);

public sealed class HardwarePowerProvider : IDisposable
{
    private static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(5);
    private readonly IntelTelemetryProvider _intel = new();
    private readonly Action<string>? _log;
    private readonly List<string> _notes = [];
    private readonly Dictionary<string, DateTimeOffset> _sensorTimes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reportedUpdateErrors = new(StringComparer.Ordinal);
    private Computer? _computer;
    private string? _openError;
    private DateTimeOffset _lastSlowUpdate;
    private bool _slowInitialized;
    private long _nextOpenAttempt;

    public HardwarePowerProvider(Action<string>? log = null) => _log = log;

    public IReadOnlyList<string> InitializationNotes => _notes;

    public HardwareSnapshot Read(DateTimeOffset now)
    {
        var reason = _openError ?? "未找到可用的硬件传感器，请检查 PawnIO 驱动及设备支持情况。";
        if (_computer is null) {
            if (Environment.TickCount64 >= _nextOpenAttempt) TryOpen();
            if (_computer is null) return Missing(now, reason);
        }

        var topLevel = _computer.Hardware.ToArray();
        var all = new List<(IHardware Hardware, HardwareInfo Info)>();
        var infos = new List<HardwareInfo>();
        var networks = NetworkInterfaces();
        foreach (var hardware in topLevel) AddHardware(hardware, null, all, infos, networks);
        var infosById = infos.ToDictionary(info => info.Id, StringComparer.Ordinal);
        var slow = ShouldUpdateSlow(now);
        var readings = new List<SensorReading>();

        foreach (var hardware in topLevel) {
            var hardwareId = hardware.Identifier.ToString();
            if (!infosById.TryGetValue(hardwareId, out var info)) continue;
            var refreshed = !IsSlowGroup(hardware.HardwareType) || slow;
            if (refreshed) {
                try {
                    hardware.Update();
                } catch (Exception error) {
                    if (_reportedUpdateErrors.Add(info.Id))
                        Note($"sensor update failed: {info.Name}: {error.GetType().Name}: {error.Message}");
                }
            }
            CollectSensors(hardware, info, refreshed, now, infosById, readings);
        }

        if (readings.Count > Protocol.MaxSensors) {
            readings = readings
                .OrderBy(reading => SensorMapping.Priority(reading.Kind))
                .ThenBy(reading => reading.HardwareId, StringComparer.Ordinal)
                .ThenBy(reading => reading.Name, StringComparer.Ordinal)
                .Take(Protocol.MaxSensors)
                .ToList();
            Note($"sensor list truncated to {Protocol.MaxSensors} entries.");
        }
        var active = new HashSet<string>(readings.Select(reading => reading.Id), StringComparer.Ordinal);
        foreach (var id in _sensorTimes.Keys.Where(id => !active.Contains(id)).ToArray()) _sensorTimes.Remove(id);

        var package = ReadCpuPackage(all, now, reason, out var integrated, out var cpu, out var hasIntegratedGpu);
        var gpu = ReadGpu(all, integrated, hasIntegratedGpu, now, reason, out var gpuIsIntegrated, out var primaryGpuId);
        var input = ReadInput(all, now, reason);

        return new HardwareSnapshot(cpu, gpu, input, package, integrated, gpuIsIntegrated, primaryGpuId,
            infos.ToArray(), readings.ToArray());
    }

    private PowerReading ReadCpuPackage(List<(IHardware Hardware, HardwareInfo Info)> all, DateTimeOffset now, string reason,
        out PowerReading? integrated, out PowerReading cpu, out bool hasIntegratedGpu)
    {
        var cpuItem = all.FirstOrDefault(item => item.Info.Role == HardwareRole.Cpu);
        hasIntegratedGpu = all.Any(item => item.Info.Role == HardwareRole.GpuIntegrated);
        var package = PowerReading.Missing("LibreHardwareMonitor", "原始 CPU 封装", reason, now);
        cpu = PowerReading.Missing("LibreHardwareMonitor", "CPU", reason, now);
        integrated = null;
        if (cpuItem.Hardware is null) return package;

        var hardware = cpuItem.Hardware;
        var packageSensor = FindPower(hardware, "CPU Package", "Package");
        if (packageSensor?.Value is { } packageValue) {
            package = PowerReading.Measured(packageValue, Source(hardware, packageSensor), "原始 CPU 封装", now);
        } else {
            package = package with { Reason = "未找到 CPU 封装功率传感器。" };
        }

        var isIntel = hardware.Identifier.ToString().StartsWith("/intelcpu/", StringComparison.Ordinal);
        var graphicsSensor = FindPower(hardware, "CPU Graphics");
        if (isIntel && (graphicsSensor is not null || hasIntegratedGpu)) {
            integrated = graphicsSensor?.Value is { } graphicsValue
                ? PowerReading.Measured(graphicsValue, Source(hardware, graphicsSensor), "同一 CPU 封装的核显域（RAPL PP1）", now)
                : PowerReading.Missing($"LibreHardwareMonitor · {hardware.Name} · CPU Graphics (RAPL PP1)",
                    "同一 CPU 封装的核显域（RAPL PP1）", "核显域尚未提供有效的同步功率读数。", now);
            cpu = CpuPowerAccounting.ExcludeIntegratedGraphics(package, integrated, now);
        } else {
            cpu = package with {
                Coverage = isIntel
                    ? "CPU 封装（未检测到可用核显域）"
                    : "CPU 封装（此设备的核显包含关系未确认，未进行推测性扣除）",
            };
        }
        return package;
    }

    private PowerReading ReadGpu(List<(IHardware Hardware, HardwareInfo Info)> all, PowerReading? integrated,
        bool hasIntegratedGpu, DateTimeOffset now, string reason, out bool? gpuIsIntegrated, out string? primaryGpuId)
    {
        var gpus = all.Where(item => item.Info.Role is HardwareRole.GpuDiscrete or HardwareRole.GpuIntegrated).ToArray();
        var primary = gpus.FirstOrDefault(item => item.Info.Role == HardwareRole.GpuDiscrete);
        if (primary.Hardware is null) primary = gpus.FirstOrDefault();
        primaryGpuId = primary.Info?.Id;
        gpuIsIntegrated = primary.Info is null ? null : primary.Info.Role == HardwareRole.GpuIntegrated;
        var gpu = PowerReading.Missing("LibreHardwareMonitor", "GPU", reason, now);

        if (primary.Hardware is not null) {
            var selected = FindPower(primary.Hardware, "GPU Package", "GPU Power", "GPU Total", "GPU Core");
            if (selected?.Value is { } selectedValue) {
                gpu = PowerReading.Measured(selectedValue, Source(primary.Hardware, selected), $"GPU · {selected.Name}", now);
                gpuIsIntegrated = primary.Info!.Role == HardwareRole.GpuIntegrated;
            } else {
                gpu = gpu with { Reason = "主 GPU 没有提供功率传感器。" };
            }
        } else {
            gpuIsIntegrated = null;
        }

        // The PP1 domain is a reliable fallback only when the displayed GPU is the
        // integrated one (or no discrete GPU exists). It must never replace a discrete GPU.
        if (integrated is { Status: ReadingStatus.Available } &&
            (gpuIsIntegrated == true || (primary.Info is null && hasIntegratedGpu))) {
            gpu = integrated with { Coverage = "核显功率（与 CPU 扣除项相同的 RAPL PP1 读数）" };
            gpuIsIntegrated = true;
            if (primaryGpuId is null) primaryGpuId = all.FirstOrDefault(item => item.Info.Role == HardwareRole.GpuIntegrated).Info?.Id;
        } else if (gpu.Status != ReadingStatus.Available && gpuIsIntegrated is not false) {
            var fallback = _intel.ReadIntegrated(now);
            if (fallback.Status == ReadingStatus.Available) {
                gpu = fallback;
                gpuIsIntegrated = true;
                if (primaryGpuId is null) primaryGpuId = all.FirstOrDefault(item => item.Info.Role == HardwareRole.GpuIntegrated).Info?.Id;
            } else if (gpu.Reason is null) {
                gpu = fallback;
            }
        }
        return gpu;
    }

    private static PowerReading ReadInput(List<(IHardware Hardware, HardwareInfo Info)> all, DateTimeOffset now, string reason)
    {
        foreach (var item in all.Where(item => item.Info.Role == HardwareRole.Psu)) {
            var total = FindPower(item.Hardware, "Total Input", "Total Input Power", "Input Power");
            if (total?.Value is { } value)
                return PowerReading.Measured(value, Source(item.Hardware, total), "电源整机输入", now);
        }
        return PowerReading.Missing("整机输入传感器", "整机输入", reason == "未找到可用的硬件传感器，请检查 PawnIO 驱动及设备支持情况。"
            ? "设备未提供明确覆盖整机的输入功率传感器。"
            : $"未找到整机输入功率传感器：{reason}", now);
    }

    private static HardwareSnapshot Missing(DateTimeOffset now, string reason) => new(
        PowerReading.Missing("LibreHardwareMonitor", "CPU", reason, now),
        PowerReading.Missing("LibreHardwareMonitor", "GPU", reason, now),
        PowerReading.Missing("整机输入传感器", "整机输入", "设备未提供明确覆盖整机的输入功率传感器。", now),
        PowerReading.Missing("LibreHardwareMonitor", "原始 CPU 封装", reason, now),
        null, null, null, [], []);

    private void TryOpen()
    {
        Computer? computer = null;
        try {
            computer = new Computer {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsPsuEnabled = true,
                IsMotherboardEnabled = false,
                IsMemoryEnabled = false,
                IsStorageEnabled = false,
                IsNetworkEnabled = false,
                IsControllerEnabled = false,
                IsPowerMonitorEnabled = false,
                IsBatteryEnabled = false,
            };
            computer.Open();
            _computer = computer;
            _openError = null;
            _slowInitialized = false;
            _sensorTimes.Clear();
            Note("core sensor groups opened (CPU, GPU, PSU)");
            Enable(computer, "主板", () => computer.IsMotherboardEnabled = true);
            Enable(computer, "内存", () => computer.IsMemoryEnabled = true);
            Enable(computer, "电池", () => computer.IsBatteryEnabled = true);
            Enable(computer, "网络", () => computer.IsNetworkEnabled = true);
            Enable(computer, "电源监测", () => computer.IsPowerMonitorEnabled = true);
            Enable(computer, "存储", () => computer.IsStorageEnabled = true);
        } catch (Exception error) {
            _openError = $"硬件采集初始化失败（{error.GetType().Name}）。";
            Note($"hardware sensor open failed: {error.GetType().Name}: {error.Message}");
            try { computer?.Close(); } catch { }
            _computer = null;
            _nextOpenAttempt = Environment.TickCount64 + 30_000;
        }
    }

    private void Enable(Computer computer, string name, Action enable)
    {
        try {
            enable();
            Note($"sensor group enabled: {name}");
        } catch (Exception error) {
            Note($"sensor group {name} unavailable: {error.GetType().Name}: {error.Message}");
        }
    }

    private bool ShouldUpdateSlow(DateTimeOffset now)
    {
        if (!_slowInitialized) {
            _slowInitialized = true;
            _lastSlowUpdate = now;
            return true;
        }
        if (now - _lastSlowUpdate < SlowInterval) return false;
        _lastSlowUpdate = now;
        return true;
    }

    private static bool IsSlowGroup(HardwareType type) => type is HardwareType.Motherboard or HardwareType.SuperIO or
        HardwareType.EmbeddedController or HardwareType.Memory or HardwareType.Storage or HardwareType.Network or HardwareType.Battery;

    private void CollectSensors(IHardware hardware, HardwareInfo info, bool refreshed, DateTimeOffset now,
        IReadOnlyDictionary<string, HardwareInfo> infosById, List<SensorReading> readings)
    {
        foreach (var sensor in hardware.Sensors) {
            if (sensor.Value is not { } raw) continue;
            var kind = SensorMapping.Kind(sensor.SensorType);
            var value = (double)raw;
            if (!SensorMapping.IsPlausible(kind, value)) continue;
            var id = sensor.Identifier.ToString();
            DateTimeOffset sampledAt;
            if (refreshed) {
                sampledAt = now;
                _sensorTimes[id] = now;
            } else if (!_sensorTimes.TryGetValue(id, out sampledAt)) {
                sampledAt = now;
                _sensorTimes[id] = now;
            }
            readings.Add(new SensorReading(id, info.Id, sensor.Name, kind, SensorMapping.Unit(kind), value,
                sampledAt, ReadingStatus.Available));
        }
        foreach (var sub in hardware.SubHardware)
            if (infosById.TryGetValue(sub.Identifier.ToString(), out var subInfo))
                CollectSensors(sub, subInfo, refreshed, now, infosById, readings);
    }

    private static void AddHardware(IHardware hardware, string? parentId,
        List<(IHardware Hardware, HardwareInfo Info)> all, List<HardwareInfo> infos,
        IReadOnlyDictionary<string, NetworkInterface> networks)
    {
        if (hardware.HardwareType == HardwareType.Network && IsVirtualNetwork(hardware, networks)) return;
        var id = hardware.Identifier.ToString();
        var info = new HardwareInfo(id, hardware.Name, SensorMapping.Role(hardware.HardwareType, id), parentId);
        all.Add((hardware, info));
        infos.Add(info);
        foreach (var sub in hardware.SubHardware) AddHardware(sub, id, all, infos, networks);
    }

    private static IReadOnlyDictionary<string, NetworkInterface> NetworkInterfaces()
    {
        try {
            return NetworkInterface.GetAllNetworkInterfaces().ToDictionary(network => network.Id, StringComparer.Ordinal);
        } catch {
            return new Dictionary<string, NetworkInterface>(StringComparer.Ordinal);
        }
    }

    private static bool IsVirtualNetwork(IHardware hardware, IReadOnlyDictionary<string, NetworkInterface> networks)
    {
        var id = hardware.Identifier.ToString();
        var nicId = id.StartsWith("/nic/", StringComparison.Ordinal) ? Uri.UnescapeDataString(id[5..]) : null;
        NetworkInterface? nic = null;
        if (nicId is not null) networks.TryGetValue(nicId, out nic);
        var text = $"{hardware.Name} {nic?.Name} {nic?.Description}".ToLowerInvariant();
        if (nic is not null && nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) return true;
        return text.Contains("filter driver", StringComparison.Ordinal) ||
            text.Contains("qos packet", StringComparison.Ordinal) ||
            text.Contains("native wifi", StringComparison.Ordinal) ||
            text.Contains("pseudo-interface", StringComparison.Ordinal) ||
            text.Contains("teredo", StringComparison.Ordinal) ||
            text.Contains("isatap", StringComparison.Ordinal) ||
            text.Contains("wan miniport", StringComparison.Ordinal) ||
            text.Contains("wi-fi direct", StringComparison.Ordinal) ||
            text.Contains("lightweight filter", StringComparison.Ordinal) ||
            text.Contains("bluetooth", StringComparison.Ordinal) ||
            text.Contains("kernel debugger", StringComparison.Ordinal) ||
            text.Contains("内核调试器", StringComparison.Ordinal) ||
            text.Contains("本地连接*", StringComparison.Ordinal) ||
            text.Contains("local area connection*", StringComparison.Ordinal);
    }

    private static ISensor? FindPower(IHardware hardware, params string[] names) =>
        hardware.Sensors.FirstOrDefault(sensor => sensor.SensorType == SensorType.Power &&
            names.Any(name => string.Equals(sensor.Name, name, StringComparison.OrdinalIgnoreCase)));

    private static string Source(IHardware hardware, ISensor sensor) =>
        $"LibreHardwareMonitor · {hardware.Name} · {sensor.Name}";

    private void Note(string message)
    {
        _notes.Add(message);
        if (_notes.Count > 64) _notes.RemoveAt(0);
        try { _log?.Invoke(message); } catch { }
    }

    public void Dispose()
    {
        _intel.Dispose();
        try { _computer?.Close(); } catch { }
        _computer = null;
    }
}
