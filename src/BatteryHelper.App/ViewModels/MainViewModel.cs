using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using BatteryHelper.Core;

namespace BatteryHelper.App;

internal sealed class MainViewModel : ObservableObject
{
    private static readonly string[] ComputedMetricIds = [
        MetricIds.PowerSupply, MetricIds.PowerTotal, MetricIds.PowerInput, MetricIds.PowerCpuGpu,
        MetricIds.BatteryPercent, MetricIds.BatteryHealth, MetricIds.SystemUptime,
    ];
    private readonly Dictionary<string, SensorRowViewModel> _rows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MetricChoiceViewModel> _choices = new(StringComparer.Ordinal);
    private string _search = "";
    private bool _availableOnly;
    private AppSettings _settings = new();
    private PowerSnapshot _snapshot = PowerSnapshot.Empty("正在连接采集服务。");
    private MetricSet _metrics;
    private DisplayFrame _frame;
    private AppDiagnostics? _diagnostics;

    public MainViewModel()
    {
        _metrics = MetricEvaluator.Evaluate(_snapshot, _settings);
        _frame = DisplayComposer.Compose(_snapshot, _settings, _metrics);
        SensorsView = (ListCollectionView)CollectionViewSource.GetDefaultView(Sensors);
        SensorsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SensorRowViewModel.GroupLabel)));
        SensorsView.SortDescriptions.Add(new SortDescription(nameof(SensorRowViewModel.GroupOrder), ListSortDirection.Ascending));
        SensorsView.SortDescriptions.Add(new SortDescription(nameof(SensorRowViewModel.SortKey), ListSortDirection.Ascending));
        SensorsView.SortDescriptions.Add(new SortDescription(nameof(SensorRowViewModel.Name), ListSortDirection.Ascending));
        SensorsView.Filter = FilterSensor;
        BuildMetricChoices();
    }

    public ObservableCollection<SensorRowViewModel> Sensors { get; } = [];
    public ListCollectionView SensorsView { get; }
    public ObservableCollection<MetricChoiceViewModel> Metrics { get; } = [];
    public MetricSet MetricsSet => _metrics;
    public PowerSnapshot Snapshot => _snapshot;
    public AppSettings Settings => _settings;
    public DisplayFrame Frame => _frame;
    public AppDiagnostics? Diagnostics => _diagnostics;

    public string Search {
        get => _search;
        set { if (Set(ref _search, value)) SensorsView.Refresh(); }
    }

    public bool AvailableOnly {
        get => _availableOnly;
        set { if (Set(ref _availableOnly, value)) SensorsView.Refresh(); }
    }

    public bool HasDiagnostics => _diagnostics is not null;

    public MetricValue? Get(string id) => _metrics.Get(id);

    public void EnsureMetricChoice(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || Metrics.Any(choice => choice.Id == id)) return;
        var definition = MetricCatalog.Find(id);
        var label = definition?.Label ?? id;
        var group = definition is null ? "自定义" : MetricGroupLabel(definition.Group);
        var order = definition is null ? 9100 : MetricGroupOrder(definition.Group);
        var detail = definition?.Description ?? (MetricCatalog.IsRawId(id) ? "当前传感器未提供。" : "未知指标。");
        Metrics.Add(new MetricChoiceViewModel(id, label, group, order, detail));
    }

    public void Update(PowerSnapshot snapshot, MetricSet metrics, AppSettings settings, DisplayFrame frame, AppDiagnostics diagnostics)
    {
        _snapshot = snapshot; _metrics = metrics; _settings = settings; _frame = frame; _diagnostics = diagnostics;
        UpdateSensors(snapshot, metrics, settings);
        UpdateMetricChoices(metrics);
        Raise(nameof(MetricsSet)); Raise(nameof(Snapshot)); Raise(nameof(Settings)); Raise(nameof(Frame));
        Raise(nameof(Diagnostics)); Raise(nameof(HasDiagnostics));
    }

    public void ResetMinMax()
    {
        foreach (var row in Sensors) row.ResetMinMax();
    }

    private void UpdateSensors(PowerSnapshot snapshot, MetricSet metrics, AppSettings settings)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        var changed = false;
        var hardware = (snapshot.Hardware ?? []).GroupBy(item => item.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var order = 0;
        foreach (var group in (snapshot.Sensors ?? [])
                     .GroupBy(sensor => sensor.HardwareId, StringComparer.Ordinal)
                     .OrderBy(group => RoleOrder(RoleOf(group.Key, hardware)), Comparer<int>.Default)
                     .ThenBy(group => hardware.TryGetValue(group.Key, out var info) ? info.Name : group.Key, StringComparer.CurrentCultureIgnoreCase)) {
            var info = hardware.TryGetValue(group.Key, out var found)
                ? found
                : new HardwareInfo(group.Key, group.Key, HardwareRoleResolver.FromId(group.Key));
            var groupLabel = $"{RoleLabel(info.Role)} · {info.Name}";
            var groupOrder = RoleOrder(info.Role) * 100 + order++;
            foreach (var sensor in group.OrderBy(sensor => KindOrder(sensor.Kind)).ThenBy(sensor => sensor.Name, StringComparer.CurrentCultureIgnoreCase)) {
                if (!_rows.TryGetValue(sensor.Id, out var row)) {
                    row = new SensorRowViewModel(sensor.Id, groupOrder, groupLabel, info.Name, sensor.Name, sensor.Unit);
                    _rows[sensor.Id] = row;
                    Sensors.Add(row);
                    changed = true;
                }
                row.Update(sensor, metrics.Get(MetricIds.RawPrefix + sensor.Id), groupOrder, groupLabel, info.Name, settings);
                active.Add(sensor.Id);
            }
        }
        foreach (var id in ComputedMetricIds) {
            if (metrics.Get(id) is not { } metric) continue;
            var key = "metric:" + id;
            if (!_rows.TryGetValue(key, out var row)) {
                row = new SensorRowViewModel(key, 9000, "计算指标", "BatteryHelper", metric.Label, metric.Unit);
                _rows[key] = row;
                Sensors.Add(row);
                changed = true;
            }
            row.UpdateComputed(metric, 9000, settings);
            active.Add(key);
        }
        foreach (var id in _rows.Keys.Where(id => !active.Contains(id)).ToArray()) {
            var row = _rows[id];
            _rows.Remove(id);
            Sensors.Remove(row);
            changed = true;
        }
        if (changed) SensorsView.Refresh();
    }

    private void BuildMetricChoices()
    {
        foreach (var definition in MetricCatalog.All.OrderBy(metric => MetricGroupOrder(metric.Group)).ThenBy(metric => metric.Label, StringComparer.CurrentCultureIgnoreCase))
            EnsureChoice(definition.Id, definition.Label, MetricGroupLabel(definition.Group),
                MetricGroupOrder(definition.Group), definition.Description, definition.Id);
    }

    private void UpdateMetricChoices(MetricSet metrics)
    {
        foreach (var definition in MetricCatalog.All)
            EnsureChoice(definition.Id, definition.Label, MetricGroupLabel(definition.Group),
                MetricGroupOrder(definition.Group), definition.Description, definition.Id);
        foreach (var sensor in _snapshot.Sensors ?? []) {
            var id = MetricIds.RawPrefix + sensor.Id;
            var hardware = (_snapshot.Hardware ?? []).FirstOrDefault(item => item.Id == sensor.HardwareId);
            var label = hardware is null ? sensor.Name : $"{hardware.Name} · {sensor.Name}";
            EnsureChoice(id, label, "原始传感器", 9000, $"{RoleLabel(hardware?.Role ?? HardwareRoleResolver.FromId(sensor.HardwareId))} · {sensor.Unit}", sensor.Id);
        }
        foreach (var choice in Metrics)
            choice.Update(metrics.Get(choice.Id));
    }

    private void EnsureChoice(string id, string label, string group, int groupOrder, string detail, string key)
    {
        if (_choices.ContainsKey(key) || Metrics.Any(choice => choice.Id == id)) return;
        var choice = new MetricChoiceViewModel(id, label, group, groupOrder, detail);
        _choices[key] = choice;
        var index = Metrics.Count;
        while (index > 0 && Metrics[index - 1].GroupOrder > choice.GroupOrder) index--;
        Metrics.Insert(index, choice);
    }

    private bool FilterSensor(object item)
    {
        if (item is not SensorRowViewModel row) return false;
        if (AvailableOnly && !row.IsAvailable) return false;
        if (string.IsNullOrWhiteSpace(Search)) return true;
        return row.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase) ||
            row.Hardware.Contains(Search, StringComparison.CurrentCultureIgnoreCase) ||
            row.GroupLabel.Contains(Search, StringComparison.CurrentCultureIgnoreCase);
    }

    private static HardwareRole RoleOf(string hardwareId, IReadOnlyDictionary<string, HardwareInfo> hardware) =>
        hardware.TryGetValue(hardwareId, out var info) ? info.Role : HardwareRoleResolver.FromId(hardwareId);

    private static int RoleOrder(HardwareRole role) => role switch {
        HardwareRole.Cpu => 0,
        HardwareRole.GpuIntegrated => 1,
        HardwareRole.GpuDiscrete => 2,
        HardwareRole.Motherboard => 3,
        HardwareRole.Memory => 4,
        HardwareRole.Storage => 5,
        HardwareRole.Network => 6,
        HardwareRole.Battery => 7,
        HardwareRole.Psu => 8,
        _ => 9,
    };

    private static string RoleLabel(HardwareRole role) => role switch {
        HardwareRole.Cpu => "CPU",
        HardwareRole.GpuIntegrated => "GPU（核显）",
        HardwareRole.GpuDiscrete => "GPU（独显）",
        HardwareRole.Motherboard => "主板",
        HardwareRole.Memory => "内存",
        HardwareRole.Storage => "存储",
        HardwareRole.Network => "网络",
        HardwareRole.Battery => "电池",
        HardwareRole.Psu => "电源",
        _ => "其他",
    };

    private static int KindOrder(SensorKind kind) => kind switch {
        SensorKind.Power => 0,
        SensorKind.Temperature => 1,
        SensorKind.Load => 2,
        SensorKind.Clock => 3,
        SensorKind.Fan => 4,
        SensorKind.Voltage => 5,
        SensorKind.Current => 6,
        SensorKind.Data => 7,
        SensorKind.Throughput => 8,
        SensorKind.Level => 9,
        SensorKind.TimeSpan => 10,
        SensorKind.Energy => 11,
        _ => 12,
    };

    private static int MetricGroupOrder(MetricGroup group) => group switch {
        MetricGroup.Power => 0,
        MetricGroup.Temperature => 1,
        MetricGroup.Load => 2,
        MetricGroup.Clock => 3,
        MetricGroup.Fan => 4,
        MetricGroup.Voltage => 5,
        MetricGroup.Battery => 6,
        MetricGroup.Memory => 7,
        MetricGroup.Network => 8,
        MetricGroup.Storage => 9,
        MetricGroup.System => 10,
        _ => 11,
    };

    private static string MetricGroupLabel(MetricGroup group) => group switch {
        MetricGroup.Power => "功率",
        MetricGroup.Temperature => "温度",
        MetricGroup.Load => "负载",
        MetricGroup.Clock => "频率",
        MetricGroup.Fan => "风扇",
        MetricGroup.Voltage => "电压",
        MetricGroup.Battery => "电池",
        MetricGroup.Memory => "内存",
        MetricGroup.Network => "网络",
        MetricGroup.Storage => "存储",
        MetricGroup.System => "系统",
        _ => "原始传感器",
    };
}
