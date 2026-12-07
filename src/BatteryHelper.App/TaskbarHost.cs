using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using BatteryHelper.Core;
using Forms = System.Windows.Forms;

namespace BatteryHelper.App;

// The display is always a child of Explorer's taskbar. A separate hidden WPF
// control window receives broadcasts and recreates this child after Explorer restarts.
internal sealed class TaskbarHost : IDisposable
{
    private PowerCanvas? _canvas;
    private DisplayFrame _frame;
    private AppSettings _settings;
    private int _tier;
    private bool _fresh;
    public event Action? DetailsRequested;
    public IntPtr Handle => _canvas is { IsDisposed: false, IsHandleCreated: true } ? _canvas.Handle : IntPtr.Zero;
    public long ParentHandle { get; private set; }
    public int Generation { get; private set; }
    public string? Reason { get; private set; }
    public PlacementResult LastPlacement { get; private set; }
    public bool Visible => Handle != IntPtr.Zero && Native.IsWindowVisible(Handle);
    public int Tier => _tier;
    public DisplayFrame Frame => _frame;
    public object RenderState => new {
        Renderer = "GDI per-pixel alpha layered child",
        Moves,
        ZOrderRepairs,
        Width = _canvas?.ClientSize.Width,
        Height = _canvas?.ClientSize.Height,
        PaintCount = _canvas?.PaintCount,
        Surface = _canvas?.Surface,
        _canvas?.Error,
        Tier = _tier,
    };
    public bool HitTestOwnWindow() => _canvas?.HitTestOwnWindow() == true;
    public bool TransparentBackgroundPassesThrough() => _canvas?.TransparentBackgroundPassesThrough() == true;

    public TaskbarHost(AppSettings settings, DisplayFrame frame)
    {
        _settings = settings;
        _frame = frame;
    }

    public void Update(DisplayFrame frame, AppSettings settings)
    {
        _frame = frame; _settings = settings;
        _canvas?.SetDisplay(frame, _tier, settings);
    }

    /// <summary>Keeps a healthy child window and its last frame across resume/unlock.</summary>
    public void Revalidate()
    {
        if (_canvas is not { IsDisposed: false, IsHandleCreated: true } canvas) return;
        var parent = Native.GetParent(canvas.Handle);
        if (!Native.IsWindow(parent) || Native.ClassName(parent) is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd"))
            DisposeCanvas();
    }

    public void Place(PlacementResult placement, bool hidden)
    {
        LastPlacement = placement;
        if (hidden || placement.TaskbarHidden) {
            Hide();
            Reason = placement.TaskbarHidden ? "任务栏已隐藏或正在自动隐藏。" : "显示已关闭、全屏或正在恢复。";
            return;
        }
        if (!placement.Embedded || placement.ParentHandle == 0) {
            Reason = placement.Reason;
            // A transient UI Automation refresh must not make an already visible
            // display disappear. A genuinely crowded taskbar still hides.
            if (placement.Waiting && Handle != IntPtr.Zero) {
                return;
            }
            Hide();
            return;
        }
        var parent = new IntPtr(placement.ParentHandle);
        if (!Native.IsWindow(parent)) {
            Reason = "正在等待任务栏恢复。";
            DisposeCanvas();
            return;
        }
        if (Handle == IntPtr.Zero || !Native.IsWindow(Handle) || Native.GetParent(Handle) != parent) {
            DisposeCanvas();
            var oldContext = Native.SetThreadDpiAwarenessContext(Native.GetWindowDpiAwarenessContext(parent));
            try {
                _canvas = new PowerCanvas(parent, placement.Rect.Width, placement.Rect.Height);
                _fresh = true;
                _canvas.Click += (_, _) => DetailsRequested?.Invoke();
                _canvas.SetDisplay(_frame, placement.Tier, _settings);
                _ = _canvas.Handle;
                ParentHandle = placement.ParentHandle; Generation++;
            } catch (Exception error) {
                DisposeCanvas(); Reason = $"任务栏挂载失败（{error.GetType().Name}），将自动重试。"; return;
            } finally { if (oldContext != IntPtr.Zero) Native.SetThreadDpiAwarenessContext(oldContext); }
        }
        var created = _fresh; _fresh = false;
        _tier = placement.Tier;
        _canvas!.SetTier(_tier);
        _canvas.SetDisplay(_frame, _tier, _settings);
        // Move only when the rectangle or visibility actually changed; a redundant
        // SetWindowPos every second is wasted work inside Explorer's window tree.
        var current = Native.GetWindowRect(Handle, out var live)
            ? new PixelRect(live.Left, live.Top, live.Right, live.Bottom) : default;
        if (current != placement.Rect || !Native.IsWindowVisible(Handle)) {
            var origin = new Point(placement.Rect.Left, placement.Rect.Top);
            if (!Native.ScreenToClient(parent, ref origin)) {
                Reason = "任务栏坐标转换失败，正在重试。";
                return;
            }
            // First placement goes to the top of the taskbar's children; later moves keep z-order.
            var flags = Native.SwpNoActivate | Native.SwpShowWindow | (created ? 0u : Native.SwpNoZOrder);
            if (!Native.SetWindowPos(Handle, IntPtr.Zero, origin.X, origin.Y, placement.Rect.Width, placement.Rect.Height, flags)) {
                Reason = "任务栏位置变化，正在重试。";
                return;
            }
            Moves++;
        }
        if (RestoreChildOrder(Handle, parent, out var occluder) && (++ZOrderRepairs <= 20 || ZOrderRepairs % 100 == 0))
            Lifecycle.Log($"display z-order restored above Explorer host 0x{occluder.ToInt64():X} (repair {ZOrderRepairs})");
        Reason = placement.Retained ? (placement.Stale ? "任务栏布局查询中，暂用上次位置。" : "任务栏空位刷新中，暂用上次位置。") : null;
    }

    public int Moves { get; private set; }
    public int ZOrderRepairs { get; private set; }

    /// <summary>
    /// Explorer can insert its XAML host (DesktopWindowContentBridge) above an attached
    /// child, which leaves the display "visible" but fully covered. Put the display
    /// directly above that host again; never promote anything else or use TOPMOST.
    /// Ported from TaskbarLyrics' EmbeddedTaskbarAnchor.RestoreTaskbarChildOrder.
    /// </summary>
    private static bool RestoreChildOrder(IntPtr window, IntPtr parent, out IntPtr occluder)
    {
        occluder = IntPtr.Zero;
        if (window == IntPtr.Zero || Native.GetParent(window) != parent || !Native.IsWindowVisible(window) ||
            !Native.GetWindowRect(window, out var own)) return false;
        var explorer = Native.ProcessOf(parent);
        if (explorer == 0) return false;
        var ownRect = new PixelRect(own.Left, own.Top, own.Right, own.Bottom);
        var visited = 0;
        for (var sibling = Native.GetWindow(window, Native.GwHwndPrev); sibling != IntPtr.Zero && visited++ < 64;
             sibling = Native.GetWindow(sibling, Native.GwHwndPrev)) {
            if (Native.ProcessOf(sibling) != explorer || !Native.IsWindowVisible(sibling)) continue;
            if (Native.ClassName(sibling) != "Windows.UI.Composition.DesktopWindowContentBridge") continue;
            if (!Native.GetWindowRect(sibling, out var other) ||
                !ownRect.Intersects(new PixelRect(other.Left, other.Top, other.Right, other.Bottom))) continue;
            var insertAfter = Native.GetWindow(sibling, Native.GwHwndPrev); // zero = HWND_TOP
            occluder = sibling;
            return Native.SetWindowPos(window, insertAfter, 0, 0, 0, 0,
                Native.SwpNoMove | Native.SwpNoSize | Native.SwpNoActivate);
        }
        return false;
    }

    public void Recreate() => DisposeCanvas();
    private void Hide()
    {
        if (Handle != IntPtr.Zero && Native.IsWindow(Handle)) Native.ShowWindow(Handle, 0);
    }
    private void DisposeCanvas() { _canvas?.Dispose(); _canvas = null; ParentHandle = 0; }
    public void Dispose() => DisposeCanvas();
}

// Present a premultiplied alpha surface: blank pixels reveal Explorer's taskbar,
// while text and antialiased edges retain their own opacity.
internal sealed class PowerCanvas : Forms.Control
{
    private readonly IntPtr _parent;
    private DisplayFrame _frame;
    private AppSettings _settings;
    private int _tier;
    public int PaintCount { get; private set; }
    public string? Error { get; private set; }
    public Native.AlphaSurface? Surface { get; private set; }

    public PowerCanvas(IntPtr parent, int width, int height)
    {
        _parent = parent;
        _frame = DisplayComposer.Compose(PowerSnapshot.Empty("正在连接采集服务。"), new AppSettings());
        _settings = new AppSettings();
        Size = new(width, height);
        Cursor = Forms.Cursors.Hand;
        SetStyle(Forms.ControlStyles.UserPaint | Forms.ControlStyles.AllPaintingInWmPaint | Forms.ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override Forms.CreateParams CreateParams {
        get {
            var parameters = base.CreateParams;
            parameters.Parent = _parent; parameters.Caption = "BatteryHelper.TaskbarPower";
            parameters.Style = 0x40000000 | 0x04000000;
            parameters.ExStyle = 0x08000000 | 0x00080000; // WS_EX_NOACTIVATE | WS_EX_LAYERED
            return parameters;
        }
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RefreshSurface();
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RefreshSurface();
    }
    private string? _drawn;
    public void SetTier(int tier) => _tier = tier;
    public void SetDisplay(DisplayFrame display, int tier, AppSettings settings)
    {
        _tier = tier; _settings = settings; _frame = display;
        AccessibleName = display.AccessibilityText;
        if (IsHandleCreated && Key() != _drawn) RefreshSurface();
    }
    // Everything that changes pixels: text, colours, tier, size, DPI and theme.
    private string Key() => string.Join('|', _frame.Signature,
        string.Concat(_frame.Line1.Segments.Concat(_frame.Line2.Segments).Select(segment => (int)segment.Severity)),
        _tier, _settings.ShowIcon, _settings.Density, ClientSize.Width, ClientSize.Height,
        Native.GetDpiForWindow(Handle), TaskbarRenderer.Palette());
    public bool HitTestOwnWindow() => Surface is { OpaquePixels: > 0 } surface && Native.GetWindowRect(Handle, out var rect) &&
        Native.WindowFromPoint(new(rect.Left + surface.HitPoint.X, rect.Top + surface.HitPoint.Y)) == Handle;
    public bool TransparentBackgroundPassesThrough() => Surface is { TransparentPixels: > 0 } && Native.GetWindowRect(Handle, out var rect) &&
        Native.WindowFromPoint(new(rect.Left + 1, rect.Top + 1)) != Handle;
    protected override void OnPaint(Forms.PaintEventArgs e) => RefreshSurface();
    public void RefreshSurface()
    {
        if (!IsHandleCreated || IsDisposed || ClientSize.Width < 1 || ClientSize.Height < 1) return;
        try {
            using var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(bitmap)) {
                var scale = Native.GetDpiForWindow(Handle) / 96f;
                if (!(scale > 0)) scale = 1;
                graphics.ScaleTransform(scale, scale);
                var width = (int)Math.Round(ClientSize.Width / scale);
                var height = (int)Math.Round(ClientSize.Height / scale);
                TaskbarRenderer.Draw(graphics, _frame, width, height, _tier, TaskbarRenderer.Palette(),
                    _settings.ShowIcon, _settings.Density);
            }
            Surface = Native.PresentAlpha(Handle, bitmap);
            _drawn = Key();
            PaintCount++;
            Error = null;
        } catch (Exception error) {
            Error = $"{error.GetType().Name}: {error.Message}";
        }
    }
}
