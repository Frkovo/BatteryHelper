using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatteryHelper.Core;
using WpfImage = System.Windows.Controls.Image;

namespace BatteryHelper.App;

public sealed class TaskbarPreview : Border
{
    private readonly WpfImage _image = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left };
    private DisplayFrame? _frame;
    private AppSettings _settings = new();

    public TaskbarPreview()
    {
        Child = _image;
        Padding = new Thickness(0);
        Background = System.Windows.Media.Brushes.Transparent;
        Loaded += (_, _) => RenderPreview();
    }

    public void SetFrame(DisplayFrame frame, AppSettings settings)
    {
        _frame = frame; _settings = settings;
        RenderPreview();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        RenderPreview();
    }

    private void RenderPreview()
    {
        if (_frame is null) return;
        try {
            var dpi = VisualTreeHelper.GetDpi(this);
            var scale = Math.Max(1, dpi.DpiScaleX);
            var sizes = TaskbarRenderer.Measure(_frame, _settings);
            var first = sizes.Count > 0 ? sizes[0] : new PixelSize(220, 44);
            var width = Math.Max(1, (int)Math.Ceiling(first.Width * scale));
            var height = Math.Max(1, (int)Math.Ceiling(first.Height * scale));
            using var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(bitmap)) {
                graphics.ScaleTransform((float)scale, (float)scale);
                TaskbarRenderer.Draw(graphics, _frame, first.Width, first.Height, 0, TaskbarRenderer.Palette(),
                    _settings.ShowIcon, _settings.Density);
            }
            _image.Source = ToBitmapSource(bitmap);
            _image.Width = first.Width;
            _image.Height = first.Height;
        } catch {
            // The preview is cosmetic; never let it affect the live display.
        }
    }

    private static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
        var handle = bitmap.GetHbitmap();
        try {
            var source = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        } finally {
            DeleteObject(handle);
        }
    }

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}
