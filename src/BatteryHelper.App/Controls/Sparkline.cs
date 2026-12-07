using System.Windows;
using System.Windows.Media;

namespace BatteryHelper.App;

public sealed class Sparkline : FrameworkElement
{
    private readonly List<double> _values = [];
    public Brush? Stroke { get; set; }
    public int Capacity { get; set; } = 120;
    /// <summary>Anchor the scale at zero so small fluctuations are not exaggerated into cliffs.</summary>
    public bool ZeroBased { get; set; }

    public void Push(double? value)
    {
        if (value is { } number && double.IsFinite(number)) {
            _values.Add(number);
            while (_values.Count > Capacity) _values.RemoveAt(0);
        } else if (_values.Count > 0) {
            _values.RemoveAt(0);
        }
        InvalidateVisual();
    }

    public void Clear() { _values.Clear(); InvalidateVisual(); }

    public (double Average, double Max)? Stats => _values.Count == 0 ? null : (_values.Average(), _values.Max());

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 1 || height <= 1) return;
        var brush = Stroke ?? TryFindResource("AccentBrush") as Brush ?? Brushes.MediumPurple;
        var muted = TryFindResource("MutedBrush") as Brush ?? Brushes.Gray;
        var baseline = new Pen(muted, 0.7) { DashStyle = new DashStyle([2, 4], 0) };
        drawingContext.DrawLine(baseline, new Point(0, height - 1), new Point(width, height - 1));
        if (_values.Count < 2) return;
        var min = ZeroBased ? Math.Min(0, _values.Min()) : _values.Min();
        var max = _values.Max();
        var range = max - min;
        if (range < 0.0001) range = Math.Max(1, Math.Abs(max) * 0.05);
        var step = width / Math.Max(1, _values.Count - 1);
        var points = new Point[_values.Count];
        for (var index = 0; index < _values.Count; index++) {
            var y = height - 3 - ((_values[index] - min) / range) * (height - 6);
            points[index] = new Point(index * step, y);
        }
        var geometry = new StreamGeometry();
        using (var context = geometry.Open()) {
            context.BeginFigure(new Point(points[0].X, height - 1), true, true);
            context.LineTo(points[0], true, false);
            foreach (var point in points.Skip(1)) context.LineTo(point, true, false);
            context.LineTo(new Point(points[^1].X, height - 1), true, false);
        }
        geometry.Freeze();
        var fillBrush = new SolidColorBrush(brush is SolidColorBrush solid ? solid.Color : Colors.MediumPurple) { Opacity = 0.10 };
        fillBrush.Freeze();
        drawingContext.DrawGeometry(fillBrush, null, geometry);
        var line = new StreamGeometry();
        using (var context = line.Open()) {
            context.BeginFigure(points[0], false, false);
            foreach (var point in points.Skip(1)) context.LineTo(point, true, false);
        }
        line.Freeze();
        var pen = new Pen(brush, 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        drawingContext.DrawGeometry(null, pen, line);
    }
}
