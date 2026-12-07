using BatteryHelper.Core;

namespace BatteryHelper.App;

internal sealed class MetricChoiceViewModel : ObservableObject
{
    private string _availability = "不可用";
    private bool _isAvailable;
    public MetricChoiceViewModel(string id, string label, string group, int groupOrder, string detail)
    {
        Id = id; Label = label; Group = group; GroupOrder = groupOrder; Detail = detail;
    }
    public string Id { get; }
    public string Label { get; }
    public string Group { get; }
    public int GroupOrder { get; }
    public string Detail { get; }
    public string Availability => _availability;
    public bool IsAvailable => _isAvailable;
    public string Display => $"{Label}  ·  {Group}";

    public void Update(MetricValue? metric)
    {
        _isAvailable = metric?.IsAvailable == true;
        var availability = metric is null ? "不可用" : metric.IsAvailable ? metric.Text : metric.Status == ReadingStatus.Stale ? "已过期" : "不可用";
        if (_availability != availability) { _availability = availability; Raise(nameof(Availability)); }
        Raise(nameof(IsAvailable));
    }

    public override string ToString() => Label;
}
