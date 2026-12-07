using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BatteryHelper.Core;

namespace BatteryHelper.App;

internal sealed partial class MetricCard : Border
{
    private readonly TextBlock _title = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold };
    private readonly Run _number = new() { FontSize = 28, FontWeight = FontWeights.SemiBold };
    private readonly Run _unit = new() { FontSize = 14 };
    private readonly TextBlock _value = new() { Margin = new(0, 6, 0, 2) };
    private readonly TextBlock _detail = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    public Sparkline Trend { get; } = new() { Height = 30, Margin = new(0, 8, 0, 0) };

    [GeneratedRegex(@"^(?<num>[≈~]?[-+]?\d[\d.,]*|—)\s?(?<unit>\S+)?$")]
    private static partial Regex NumberUnit();

    public MetricCard(string title, bool zeroBased = false)
    {
        _title.Text = title;
        Trend.ZeroBased = zeroBased;
        SetResourceReference(BackgroundProperty, "PanelBrush");
        SetResourceReference(BorderBrushProperty, "BorderBrush");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(12);
        Padding = new Thickness(16, 14, 16, 14);
        Margin = new Thickness(0, 0, 12, 12);
        _number.SetResourceReference(TextElement.FontFamilyProperty, "NumberFont");
        Typography.SetNumeralAlignment(_number, FontNumeralAlignment.Tabular);
        _value.Inlines.Add(_number); _value.Inlines.Add(_unit);
        _title.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _unit.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
        _detail.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var panel = new StackPanel();
        panel.Children.Add(_title); panel.Children.Add(_value); panel.Children.Add(_detail); panel.Children.Add(Trend);
        Child = panel;
    }

    public string Title { get => _title.Text; set => _title.Text = value; }

    public void Update(string value, string detail, MetricSeverity severity, double? numeric, bool push = true, string? tooltip = null)
    {
        var match = NumberUnit().Match(value);
        _number.Text = match.Success ? match.Groups["num"].Value : value;
        _unit.Text = match.Success && match.Groups["unit"].Success ? (match.Groups["unit"].Value is "%" or "°C" or "°F" ? "" : " ") + match.Groups["unit"].Value : "";
        _detail.Text = detail;
        ToolTip = tooltip;
        _number.SetResourceReference(TextElement.ForegroundProperty, _number.Text == "—" ? "MutedBrush" : severity switch {
            MetricSeverity.Critical => "CriticalBrush",
            MetricSeverity.Warning => "WarningBrush",
            _ => "TextBrush",
        });
        if (push) Trend.Push(numeric);
    }
}
