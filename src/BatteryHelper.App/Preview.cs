using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatteryHelper.Core;

namespace BatteryHelper.App;

internal static class Preview
{
    public static void Render(string[] args)
    {
        var output = args.SkipWhile(a => a != "--out").Skip(1).FirstOrDefault() ?? "preview";
        Directory.CreateDirectory(output);
        var application = new System.Windows.Application();
        var source = args.SkipWhile(a => a != "--snapshot").Skip(1).FirstOrDefault()
            ?? Path.Combine("artifacts", "validation", "sensor-probe.json");
        var sample = Load(source);
        var now = DateTimeOffset.UtcNow;
        sample = sample with {
            SampledAt = now,
            BatteryPower = sample.BatteryPower with { SampledAt = now },
            InputPower = sample.InputPower with { SampledAt = now },
            CpuPower = sample.CpuPower with { SampledAt = now },
            GpuPower = sample.GpuPower with { SampledAt = now },
            CpuPackagePower = sample.CpuPackagePower is { } package ? package with { SampledAt = now } : null,
            IntegratedGpuPower = sample.IntegratedGpuPower is { } integrated ? integrated with { SampledAt = now } : null,
            Sensors = (sample.Sensors ?? []).Select(sensor => sensor with { SampledAt = now }).ToArray(),
        };
        var settings = new AppSettings();
        var metrics = MetricEvaluator.Evaluate(sample, settings, now);
        var frame = DisplayComposer.Compose(sample, settings, metrics, null, now);
        var diagnostics = new AppDiagnostics(true, now, 0.4, 0, "Running", false,
            sample.Sensors?.Length ?? 0, sample.Hardware?.Length ?? 0, true, null, 0, false, false,
            0, "Shell_TrayWnd", new PixelRect(16, 914, 456, 958), new PixelRect(0, 912, 1536, 960), 96,
            1, 0, 0, 12, 0.4, now, "", "");
        foreach (var dark in new[] { true, false }) {
            Theme.Apply(application, dark);
            var window = new MainWindow(settings, _ => { }) { Width = 1040, Height = 780 };
            window.Update(sample, metrics, settings, frame, diagnostics);
            Save(window, Path.Combine(output, $"dashboard-{(dark ? "dark" : "light")}.png"), 1);
            window.SelectSensors();
            Save(window, Path.Combine(output, $"sensors-{(dark ? "dark" : "light")}.png"), 1);
            window.SelectSettings();
            Save(window, Path.Combine(output, $"display-{(dark ? "dark" : "light")}.png"), 1);
            window.SelectDiagnostics();
            Save(window, Path.Combine(output, $"diagnostics-{(dark ? "dark" : "light")}.png"), 1);
            window.Close();
        }
        foreach (var mode in new[] { DisplayMode.Power, DisplayMode.Temperature, DisplayMode.PowerTemperature, DisplayMode.Load }) {
            var modeSettings = settings with { Mode = mode };
            var modeMetrics = MetricEvaluator.Evaluate(sample, modeSettings, now);
            var modeFrame = DisplayComposer.Compose(sample, modeSettings, modeMetrics, mode, now);
            foreach (var dark in new[] { true, false }) {
                Theme.Apply(application, dark);
                foreach (var scale in new[] { 1d, 1.5, 2d }) {
                    SaveFrame(modeFrame, modeSettings, Path.Combine(output,
                        $"taskbar-{mode.ToString().ToLowerInvariant()}-{(dark ? "dark" : "light")}-{scale * 100:F0}.png"), scale, dark);
                }
            }
        }
        SaveUserFrames(sample, output, now);
    }

    private static void SaveUserFrames(PowerSnapshot sample, string output, DateTimeOffset now)
    {
        var settings = AppSettings.Load();
        var metrics = MetricEvaluator.Evaluate(sample, settings, now);
        var frame = DisplayComposer.Compose(sample, settings, metrics, null, now);
        foreach (var dark in new[] { true, false }) {
            Theme.Apply(System.Windows.Application.Current, dark);
            for (var tier = 0; tier < 3; tier++)
                SaveFrame(frame, settings, Path.Combine(output, $"taskbar-user-{(dark ? "dark" : "light")}-tier{tier}.png"), 2, dark, tier);
        }
    }

    private static PowerSnapshot Load(string path)
    {
        try {
            if (File.Exists(path)) {
                var text = File.ReadAllText(path);
                try {
                    if (JsonSerializer.Deserialize<PowerSnapshot>(text) is { } sample) return sample;
                } catch (JsonException) {
                    var line = File.ReadLines(path).LastOrDefault(candidate => !string.IsNullOrWhiteSpace(candidate));
                    if (line is not null && JsonSerializer.Deserialize<PowerSnapshot>(line) is { } sample) return sample;
                }
            }
        } catch { }
        return PowerSnapshot.Empty("预览：未连接采集服务。");
    }

    private static void SaveFrame(DisplayFrame frame, AppSettings settings, string path, double scale, bool dark, int tier = 0)
    {
        var sizes = TaskbarRenderer.Measure(frame, settings);
        tier = Math.Clamp(tier, 0, Math.Max(0, sizes.Count - 1));
        var size = sizes.Count > 0 ? sizes[tier] : new PixelSize(220, 38);
        var margin = 12;
        var width = (int)Math.Ceiling(size.Width * scale) + margin * 2;
        var height = (int)Math.Ceiling(size.Height * scale) + margin * 2;
        using var background = new System.Drawing.Bitmap(width, height);
        using (var graphics = System.Drawing.Graphics.FromImage(background)) {
            graphics.Clear(dark ? System.Drawing.Color.FromArgb(27, 27, 29) : System.Drawing.Color.FromArgb(231, 231, 235));
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        }
        using (var frameBitmap = new System.Drawing.Bitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale),
                   System.Drawing.Imaging.PixelFormat.Format32bppPArgb)) {
            using (var graphics = System.Drawing.Graphics.FromImage(frameBitmap)) {
                graphics.ScaleTransform((float)scale, (float)scale);
                TaskbarRenderer.Draw(graphics, frame, size.Width, size.Height, tier, TaskbarRenderer.Palette(),
                    settings.ShowIcon, settings.Density);
            }
            using var outputGraphics = System.Drawing.Graphics.FromImage(background);
            outputGraphics.DrawImage(frameBitmap, margin, margin);
        }
        background.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void Save(Window window, string path, double scale)
    {
        var root = (FrameworkElement)window.Content;
        root.Measure(new(window.Width, window.Height)); root.Arrange(new(0, 0, window.Width, window.Height)); root.UpdateLayout();
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen()) {
            context.DrawRectangle(window.Background, null, new Rect(0, 0, window.Width, window.Height));
            context.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null,
                new Rect(root.Margin.Left, root.Margin.Top, window.Width - root.Margin.Left - root.Margin.Right,
                    window.Height - root.Margin.Top - root.Margin.Bottom));
        }
        var target = new RenderTargetBitmap((int)Math.Ceiling(window.Width * scale), (int)Math.Ceiling(window.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(drawing);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(target));
        using var stream = File.Create(path); encoder.Save(stream);
    }
}
