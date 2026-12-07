using System.Text;

namespace BatteryHelper.Core;

public sealed record DisplaySegment(string Label, string Text, MetricSeverity Severity, string? Reason, string? Source)
{
    public string Display => string.IsNullOrEmpty(Text) ? Label : string.IsNullOrEmpty(Label) ? Text : $"{Label} {Text}";
}

public sealed record DisplayLine(IReadOnlyList<DisplaySegment> Segments)
{
    public string Text => Segments.Count == 0 ? "" : string.Join(" · ", Segments.Select(segment => segment.Display));
}

public sealed record DisplayFrame(DisplayMode Mode, string Icon, DisplayLine Line1, DisplayLine Line2,
    bool TwoLine, string Title, string Tooltip, string AccessibilityText)
{
    public string PrimaryText => Line1.Text;
    public string SecondaryText => TwoLine ? Line2.Text : "";
    public string Text => TwoLine && SecondaryText.Length > 0 ? $"{PrimaryText}  ·  {SecondaryText}" : PrimaryText;
    public string Signature => $"{Mode}|{TwoLine}|{Icon}|{PrimaryText}|{SecondaryText}";
}

public static class DisplayComposer
{
    public static DisplayFrame Compose(PowerSnapshot raw, AppSettings settings, MetricSet? metrics = null,
        DisplayMode? modeOverride = null, DateTimeOffset? time = null)
    {
        var now = time ?? DateTimeOffset.UtcNow;
        var sample = raw.Fresh(now);
        var set = metrics ?? MetricEvaluator.Evaluate(sample, settings, now);
        var mode = modeOverride ?? settings.Mode;
        if (!Enum.IsDefined(mode)) mode = DisplayMode.Power;
        var line1Ids = IdsFor(mode, settings, first: true);
        var line2Ids = IdsFor(mode, settings, first: false);
        var line1 = BuildLine(line1Ids, set, sample, settings, now);
        var line2 = BuildLine(line2Ids, set, sample, settings, now);
        var twoLine = settings.Layout == DisplayLayout.TwoLine;
        var icon = IconFor(mode, line1Ids, set, sample);
        var title = DisplayPresets.Title(mode);
        var tooltip = BuildTooltip(title, line1, line2, twoLine);
        var accessibility = BuildAccessibility(title, line1, line2);
        return new(mode, icon, line1, line2, twoLine, title, tooltip, accessibility);
    }

    private static string[] IdsFor(DisplayMode mode, AppSettings settings, bool first)
    {
        if (mode != DisplayMode.Custom) {
            var preset = first ? DisplayPresets.Line1(mode) : DisplayPresets.Line2(mode);
            return preset.Take(3).ToArray();
        }
        var custom = first ? settings.Line1 : settings.Line2;
        if (custom is { Length: > 0 }) return custom.Take(3).ToArray();
        var fallback = first ? DisplayPresets.Line1(DisplayMode.Power) : DisplayPresets.Line2(DisplayMode.Power);
        return fallback.Take(3).ToArray();
    }

    private static DisplayLine BuildLine(string[] ids, MetricSet metrics, PowerSnapshot sample,
        AppSettings settings, DateTimeOffset now)
    {
        var segments = new List<DisplaySegment>();
        foreach (var id in ids) {
            var metric = metrics.Get(id);
            if (metric is null && MetricCatalog.IsRawId(id)) {
                var sensorId = id[MetricIds.RawPrefix.Length..];
                metric = MetricEvaluator.EvaluateRaw(sample, sensorId, settings, now);
            }
            if (metric is null) {
                var label = MetricCatalog.LabelOrId(id);
                segments.Add(new DisplaySegment(label, "—", MetricSeverity.Normal, "该指标当前不可用。", null));
                continue;
            }
            segments.Add(new DisplaySegment(metric.ShortLabel, metric.Text, metric.Severity, metric.Reason, metric.Source));
        }
        return new DisplayLine(segments);
    }

    private static string IconFor(DisplayMode mode, string[] line1Ids, MetricSet metrics, PowerSnapshot sample) => mode switch {
        DisplayMode.Power => PowerPresentation.ResolveFresh(sample).Icon,
        DisplayMode.Temperature => "thermometer",
        DisplayMode.PowerTemperature => "bolt",
        DisplayMode.Load => "gauge",
        _ => IconForId(line1Ids.FirstOrDefault(id => metrics.Get(id) is not null), metrics),
    };

    private static string IconForId(string? id, MetricSet metrics)
    {
        var definition = metrics.Get(id)?.Definition;
        if (definition is null) return "chip";
        return definition.Kind switch {
            SensorKind.Temperature => "thermometer",
            SensorKind.Fan => "fan",
            SensorKind.Load or SensorKind.Level or SensorKind.Control => "gauge",
            SensorKind.Power => "bolt",
            _ => "chip",
        };
    }

    private static string BuildTooltip(string title, DisplayLine line1, DisplayLine line2, bool twoLine)
    {
        var builder = new StringBuilder();
        builder.Append("BatteryHelper · ").Append(title);
        if (line1.Segments.Count > 0) builder.Append('\n').Append("第一行：").Append(line1.Text);
        if (twoLine && line2.Segments.Count > 0) builder.Append('\n').Append("第二行：").Append(line2.Text);
        foreach (var segment in line1.Segments.Concat(line2.Segments)) {
            if (segment.Source is null && segment.Reason is null) continue;
            builder.Append('\n').Append("· ").Append(segment.Display);
            if (segment.Source is { Length: > 0 } source) builder.Append("  ").Append(source);
            if (segment.Reason is { Length: > 0 } reason) builder.Append("  ").Append(reason);
        }
        builder.Append('\n').Append("点击打开硬件监控");
        return builder.ToString();
    }

    private static string BuildAccessibility(string title, DisplayLine line1, DisplayLine line2)
    {
        var parts = new List<string> { title };
        foreach (var segment in line1.Segments.Concat(line2.Segments)) {
            var text = segment.Display;
            if (segment.Reason is { Length: > 0 } reason) text += "，" + reason;
            parts.Add(text);
        }
        return string.Join("，", parts);
    }
}
