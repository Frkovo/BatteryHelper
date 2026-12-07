using BatteryHelper.Core;

namespace BatteryHelper.App;

internal sealed class SensorRowViewModel : ObservableObject
{
    private string _groupLabel;
    private int _groupOrder;
    private string _hardware;
    private string _name;
    private string _unit;
    private string _valueText = "—";
    private string _minText = "—";
    private string _maxText = "—";
    private string _statusText = "不可用";
    private string _reason = "";
    private string _source = "";
    private string _sourceShort = "";
    private string _sortKey = "";
    private string _ageText = "";
    private bool _available;
    private double? _min;
    private double? _max;
    private SensorKind _kind = SensorKind.Other;
    private int _decimals = 1;
    private TemperatureUnit _temperature = TemperatureUnit.Celsius;

    public SensorRowViewModel(string id, int groupOrder, string groupLabel, string hardware, string name, string unit)
    {
        Id = id; _groupOrder = groupOrder; _groupLabel = groupLabel; _hardware = hardware; _name = name; _unit = unit;
    }

    public string Id { get; }
    public string GroupLabel => _groupLabel;
    public int GroupOrder => _groupOrder;
    public string Hardware => _hardware;
    public string Name => _name;
    public string Unit => _unit;
    public string Source => _source;
    public string SourceShort => _sourceShort;
    public string SortKey => _sortKey;
    public string ValueText => _valueText;
    public string MinText => _minText;
    public string MaxText => _maxText;
    public string StatusText => _statusText;
    public string Reason => _reason;
    public string AgeText => _ageText;
    public bool IsAvailable => _available;
    public double? Value { get; private set; }

    public void Update(SensorReading sensor, MetricValue? metric, int groupOrder, string groupLabel, string hardware,
        AppSettings settings)
    {
        if (_groupOrder != groupOrder) { _groupOrder = groupOrder; Raise(nameof(GroupOrder)); }
        if (_groupLabel != groupLabel) { _groupLabel = groupLabel; Raise(nameof(GroupLabel)); }
        if (_hardware != hardware) { _hardware = hardware; Raise(nameof(Hardware)); }
        if (_name != sensor.Name) { _name = sensor.Name; Raise(nameof(Name)); }
        _source = metric?.Source ?? $"LibreHardwareMonitor · {hardware} · {sensor.Name}";
        _sourceShort = "LibreHardwareMonitor";
        _sortKey = $"{KindOrder(sensor.Kind):D2}-{NaturalIndex(sensor.Name):D4}-{sensor.Name}";
        _ageText = Math.Max(0, (DateTimeOffset.UtcNow - sensor.SampledAt).TotalSeconds) < 1
            ? "现在"
            : $"{Math.Max(0, (DateTimeOffset.UtcNow - sensor.SampledAt).TotalSeconds):F0}s 前";
        Raise(nameof(Source)); Raise(nameof(SourceShort)); Raise(nameof(SortKey)); Raise(nameof(AgeText));
        Apply(metric, settings);
    }

    public void UpdateComputed(MetricValue metric, int groupOrder, AppSettings settings)
    {
        if (_groupOrder != groupOrder) { _groupOrder = groupOrder; Raise(nameof(GroupOrder)); }
        if (_groupLabel != "计算指标") { _groupLabel = "计算指标"; Raise(nameof(GroupLabel)); }
        if (_hardware != "BatteryHelper") { _hardware = "BatteryHelper"; Raise(nameof(Hardware)); }
        if (_name != metric.Label) { _name = metric.Label; Raise(nameof(Name)); }
        _source = metric.Source;
        _sourceShort = metric.Source.Length > 28 ? "BatteryHelper" : metric.Source;
        _sortKey = $"90-{metric.Label}";
        _ageText = "现在";
        Raise(nameof(Source)); Raise(nameof(SourceShort)); Raise(nameof(SortKey)); Raise(nameof(AgeText));
        Apply(metric, settings);
    }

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

    private static int NaturalIndex(string name)
    {
        var digits = new System.Text.StringBuilder();
        var collecting = false;
        foreach (var character in name) {
            if (char.IsDigit(character)) { collecting = true; digits.Append(character); }
            else if (collecting) break;
        }
        return int.TryParse(digits.ToString(), out var value) ? value : 0;
    }

    private void Apply(MetricValue? metric, AppSettings settings)
    {
        _temperature = settings.Temperature;
        _unit = metric?.Unit ?? _unit;
        _kind = metric?.Definition.Kind ?? _kind;
        _decimals = metric?.Definition.Decimals ?? _decimals;
        Value = metric?.Value;
        _available = metric?.IsAvailable == true;
        _valueText = metric?.Text ?? "—";
        _statusText = metric?.Status switch {
            ReadingStatus.Available => "可用",
            ReadingStatus.Stale => "已过期",
            ReadingStatus.Error => "错误",
            _ => "不可用",
        };
        _reason = metric?.Reason ?? "";
        if (_available && Value is { } value && double.IsFinite(value)) {
            if (_min is null || value < _min) _min = value;
            if (_max is null || value > _max) _max = value;
        }
        _minText = MetricFormatter.Format(_min, _kind, _unit, _decimals, _temperature);
        _maxText = MetricFormatter.Format(_max, _kind, _unit, _decimals, _temperature);
        Raise(nameof(ValueText)); Raise(nameof(MinText)); Raise(nameof(MaxText));
        Raise(nameof(StatusText)); Raise(nameof(Reason)); Raise(nameof(IsAvailable)); Raise(nameof(Value));
        Raise(nameof(Source)); Raise(nameof(Unit)); Raise(nameof(AgeText));
    }

    public void ResetMinMax()
    {
        _min = null; _max = null;
        _minText = "—"; _maxText = "—";
        Raise(nameof(MinText)); Raise(nameof(MaxText));
    }
}
