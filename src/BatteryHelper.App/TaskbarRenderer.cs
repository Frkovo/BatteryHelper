using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text.RegularExpressions;
using BatteryHelper.Core;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfApplication = System.Windows.Application;

namespace BatteryHelper.App;

internal readonly record struct ThemePalette(Color Foreground, Color Muted, Color Accent, Color Warning, Color Critical);

/// <summary>
/// Draws the taskbar readout. Every run on a line shares one baseline: labels use the
/// CJK UI face, numbers the Segoe face (tabular digits), units a smaller muted size.
/// </summary>
internal static partial class TaskbarRenderer
{
    public const int FullHeight = 38;
    public const int CompactHeight = 24;
    public const int MinimalHeight = 22;
    public const int MinFullWidth = 96;
    public const int MaxFullWidth = 320;
    public const int MinCompactWidth = 88;
    public const int MinMinimalWidth = 56;
    private const float Inset = 8f;
    private const float IconSize = 18f;
    private const float IconGap = 7f;
    private const float LabelGap = 4f;
    private const float UnitGap = 1.5f;
    private const float SeparatorWidth = 13f;
    private const int WidthStep = 8;

    private static readonly string NumberFamily = PickFamily("Segoe UI Variable Text", "Segoe UI");
    private static readonly string LabelFamily = PickFamily("Microsoft YaHei UI", "Segoe UI");

    [GeneratedRegex(@"^(?<num>[≈~]?[-+]?\d[\d.,]*|—)\s?(?<unit>[A-Za-z°%µ/]+)?$")]
    private static partial Regex NumberUnit();

    private readonly record struct LineStyle(float Label, float Value, float Unit, bool Bold);

    private static LineStyle Primary(DisplayDensity density) =>
        density == DisplayDensity.Compact ? new(11f, 13.5f, 10f, true) : new(12f, 14.5f, 11f, true);
    private static LineStyle Secondary(DisplayDensity density) =>
        density == DisplayDensity.Compact ? new(10f, 10.5f, 9.5f, false) : new(10.5f, 11.5f, 10f, false);
    private static readonly LineStyle Single = new(11f, 13.5f, 10f, true);
    private static readonly LineStyle Minimal = new(0f, 14f, 11f, true);

    public static ThemePalette Palette()
    {
        Color Read(string key, Color fallback)
        {
            try {
                if (WpfApplication.Current?.Resources[key] is WpfSolidColorBrush brush)
                    return Color.FromArgb(brush.Color.A, brush.Color.R, brush.Color.G, brush.Color.B);
            } catch { }
            return fallback;
        }
        return new(Read("TextBrush", Color.White), Read("MutedBrush", Color.Gainsboro),
            Read("AccentBrush", Color.MediumPurple), Read("WarningBrush", Color.FromArgb(230, 163, 61)),
            Read("CriticalBrush", Color.FromArgb(229, 83, 75)));
    }

    public static IReadOnlyList<PixelSize> Measure(DisplayFrame frame, AppSettings settings)
    {
        using var bitmap = new Bitmap(1, 1);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var textX = TextX(settings.ShowIcon);
        var oneLine = !frame.TwoLine; // sizes: two-line = [full, single, minimal]; one-line = [single, minimal]

        int Fit(float content, int min) => Math.Clamp(
            (int)Math.Ceiling((content + textX + Inset) / WidthStep) * WidthStep, min, MaxFullWidth);

        var primary = MeasureLine(graphics, frame.Line1, oneLine ? Single : Primary(settings.Density));
        var full = oneLine
            ? new PixelSize(Fit(primary, MinCompactWidth), CompactHeight)
            : new PixelSize(Fit(Math.Max(primary, MeasureLine(graphics, frame.Line2, Secondary(settings.Density))), MinFullWidth),
                settings.Density == DisplayDensity.Compact ? 36 : FullHeight);
        if (!settings.AutoShrink) return [full];

        var minimalLine = new DisplayLine(frame.Line1.Segments.Take(1)
            .Select(segment => segment with { Label = "" }).ToArray());
        var minimal = new PixelSize(Math.Min(Fit(MeasureLine(graphics, minimalLine, Minimal), MinMinimalWidth), 200), MinimalHeight);
        if (oneLine) return [full, minimal];
        var compact = new PixelSize(Fit(MeasureLine(graphics, frame.Line1, Single), MinCompactWidth), CompactHeight);
        return [full, compact, minimal];
    }

    public static void Draw(Graphics graphics, DisplayFrame frame, int width, int height, int tier,
        ThemePalette palette, bool showIcon = true, DisplayDensity density = DisplayDensity.Standard)
    {
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var textX = TextX(showIcon);
        var right = width - Inset + 2f;
        if (showIcon) {
            using var pen = new Pen(palette.Foreground, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            DrawIcon(graphics, pen, frame.Icon, Inset, (height - IconSize) / 2f);
        }
        var twoLine = tier == 0 && frame.TwoLine && frame.Line2.Segments.Count > 0 && height >= 30;
        if (tier == 2 || (tier == 1 && !frame.TwoLine)) {
            var minimalLine = new DisplayLine(frame.Line1.Segments.Take(1)
                .Select(segment => segment with { Label = "" }).ToArray());
            DrawLine(graphics, minimalLine, textX, CenteredBaseline(height, Minimal), Minimal, palette, right);
            return;
        }
        if (!twoLine) {
            DrawLine(graphics, frame.Line1, textX, CenteredBaseline(height, Single), Single, palette, right);
            return;
        }
        var compact = density == DisplayDensity.Compact;
        DrawLine(graphics, frame.Line1, textX, compact ? 16f : 17f, Primary(density), palette, right);
        DrawLine(graphics, frame.Line2, textX, compact ? 31f : 33f, Secondary(density), palette, right);
    }

    private static float TextX(bool showIcon) => showIcon ? Inset + IconSize + IconGap : Inset;

    // Digits sit roughly 0.7 em above the baseline; centre that band in the box.
    private static float CenteredBaseline(int height, LineStyle style) => MathF.Round(height / 2f + style.Value * 0.36f);

    private sealed class LineFonts : IDisposable
    {
        public readonly Font Label, Value, Unit;
        public LineFonts(LineStyle style)
        {
            Label = new Font(LabelFamily, Math.Max(style.Label, 1f), FontStyle.Regular, GraphicsUnit.Pixel);
            Value = new Font(NumberFamily, style.Value, style.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            Unit = new Font(NumberFamily, style.Unit, FontStyle.Regular, GraphicsUnit.Pixel);
        }
        public void Dispose() { Label.Dispose(); Value.Dispose(); Unit.Dispose(); }
    }

    private static StringFormat Typographic()
    {
        var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        return format;
    }

    private static float Ascent(Font font)
    {
        var family = font.FontFamily;
        return font.Size * family.GetCellAscent(font.Style) / family.GetEmHeight(font.Style);
    }

    private static (string Number, string Unit) Split(string text)
    {
        var match = NumberUnit().Match(text);
        return match.Success ? (match.Groups["num"].Value, match.Groups["unit"].Value) : (text, "");
    }

    private static float MeasureLine(Graphics graphics, DisplayLine line, LineStyle style)
    {
        using var fonts = new LineFonts(style);
        using var format = Typographic();
        float Width(string text, Font font) => text.Length == 0 ? 0 : graphics.MeasureString(text, font, PointF.Empty, format).Width;
        var width = 0f;
        for (var index = 0; index < line.Segments.Count; index++) {
            var segment = line.Segments[index];
            if (!string.IsNullOrEmpty(segment.Label)) width += Width(segment.Label, fonts.Label) + LabelGap;
            var (number, unit) = Split(segment.Text);
            width += Width(number, fonts.Value);
            if (unit.Length > 0) width += UnitGap + Width(unit, fonts.Unit);
            if (index < line.Segments.Count - 1) width += SeparatorWidth;
        }
        return width;
    }

    private static void DrawLine(Graphics graphics, DisplayLine line, float x, float baseline, LineStyle style,
        ThemePalette palette, float right)
    {
        using var fonts = new LineFonts(style);
        using var format = Typographic();
        using var normal = new SolidBrush(palette.Foreground);
        using var muted = new SolidBrush(Color.FromArgb(Math.Min((int)palette.Muted.A, 235), palette.Muted));
        using var warning = new SolidBrush(palette.Warning);
        using var critical = new SolidBrush(palette.Critical);

        float Run(string text, Font font, Brush brush)
        {
            if (text.Length == 0 || x >= right) return 0;
            graphics.DrawString(text, font, brush, new PointF(x, baseline - Ascent(font)), format);
            return graphics.MeasureString(text, font, PointF.Empty, format).Width;
        }

        for (var index = 0; index < line.Segments.Count; index++) {
            var segment = line.Segments[index];
            if (!string.IsNullOrEmpty(segment.Label)) x += Run(segment.Label, fonts.Label, muted) + LabelGap;
            var (number, unit) = Split(segment.Text);
            var valueBrush = number == "—" ? muted : segment.Severity switch {
                MetricSeverity.Critical => critical,
                MetricSeverity.Warning => warning,
                _ => normal,
            };
            x += Run(number, fonts.Value, valueBrush);
            if (unit.Length > 0) { x += UnitGap; x += Run(unit, fonts.Unit, muted); }
            if (x >= right) break;
            if (index < line.Segments.Count - 1) {
                var size = Math.Max(2f, style.Value * 0.17f);
                var centre = baseline - style.Value * 0.34f;
                graphics.FillEllipse(muted, x + (SeparatorWidth - size) / 2f, centre - size / 2f, size, size);
                x += SeparatorWidth;
            }
        }
    }

    private static string PickFamily(params string[] names)
    {
        foreach (var name in names) {
            try { using var family = new FontFamily(name); return family.Name; }
            catch (ArgumentException) { }
        }
        return FontFamily.GenericSansSerif.Name;
    }

    private static void Line(Graphics graphics, Pen pen, float x1, float y1, float x2, float y2) =>
        graphics.DrawLine(pen, new PointF(x1, y1), new PointF(x2, y2));

    private static void DrawIcon(Graphics graphics, Pen pen, string icon, float x, float y)
    {
        switch (icon) {
            case "bolt":
                graphics.DrawPolygon(pen, [
                    new PointF(x + 10, y + 1), new PointF(x + 3, y + 10), new PointF(x + 8.5f, y + 10),
                    new PointF(x + 6.5f, y + 17), new PointF(x + 14, y + 7.5f), new PointF(x + 9, y + 7.5f)]);
                break;
            case "plug":
                Line(graphics, pen, x + 6.5f, y + 1, x + 6.5f, y + 5);
                Line(graphics, pen, x + 11.5f, y + 1, x + 11.5f, y + 5);
                graphics.DrawArc(pen, x + 4, y + 2, 10, 11, 0, 180);
                Line(graphics, pen, x + 4, y + 7.5f, x + 4, y + 5);
                Line(graphics, pen, x + 14, y + 7.5f, x + 14, y + 5);
                Line(graphics, pen, x + 3, y + 5, x + 15, y + 5);
                Line(graphics, pen, x + 9, y + 13, x + 9, y + 17);
                break;
            case "battery":
                graphics.DrawRectangle(pen, x + 1, y + 5, 14, 9);
                Line(graphics, pen, x + 17, y + 8, x + 17, y + 11);
                using (var fill = new SolidBrush(pen.Color))
                    graphics.FillRectangle(fill, x + 3, y + 7, 7, 5);
                break;
            case "thermometer":
                graphics.DrawEllipse(pen, x + 5, y + 11.5f, 7, 6);
                graphics.DrawArc(pen, x + 6.5f, y + 1, 4, 4, 180, 180);
                Line(graphics, pen, x + 6.5f, y + 3, x + 6.5f, y + 12);
                Line(graphics, pen, x + 10.5f, y + 3, x + 10.5f, y + 12);
                Line(graphics, pen, x + 13, y + 5, x + 15, y + 5);
                Line(graphics, pen, x + 13, y + 8, x + 15, y + 8);
                break;
            case "gauge":
                graphics.DrawArc(pen, x + 1, y + 3, 16, 16, 180, 180);
                Line(graphics, pen, x + 9, y + 11, x + 13.5f, y + 6.5f);
                Line(graphics, pen, x + 1, y + 11, x + 17, y + 11);
                break;
            case "fan":
                graphics.DrawEllipse(pen, x + 7, y + 7, 4, 4);
                graphics.DrawArc(pen, x + 6, y + 1, 7, 8, 300, 100);
                graphics.DrawArc(pen, x + 10, y + 6, 8, 7, 210, 100);
                graphics.DrawArc(pen, x + 5, y + 10, 7, 8, 110, 100);
                graphics.DrawArc(pen, x, y + 5, 8, 7, 20, 100);
                break;
            default:
                graphics.DrawRectangle(pen, x + 3, y + 3, 12, 12);
                Line(graphics, pen, x + 6, y, x + 6, y + 2); Line(graphics, pen, x + 12, y, x + 12, y + 2);
                Line(graphics, pen, x + 6, y + 16, x + 6, y + 18); Line(graphics, pen, x + 12, y + 16, x + 12, y + 18);
                Line(graphics, pen, x, y + 6, x + 2, y + 6); Line(graphics, pen, x, y + 12, x + 2, y + 12);
                Line(graphics, pen, x + 16, y + 6, x + 18, y + 6); Line(graphics, pen, x + 16, y + 12, x + 18, y + 12);
                break;
        }
    }
}
