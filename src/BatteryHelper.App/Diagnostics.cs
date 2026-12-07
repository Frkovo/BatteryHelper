using System.IO;
using System.Text.Json;
using System.Security.Principal;
using BatteryHelper.Core;
using Forms = System.Windows.Forms;

namespace BatteryHelper.App;

internal static class Diagnostics
{
    // Debug-only pixel check of the application's own visible client rectangle.
    // The normal background sampler does not take screenshots.
    public static void CaptureHost(TaskbarHost host, string? output = null)
    {
        if (!host.Visible || !Native.GetWindowRect(host.Handle, out var rect)) return;
        if (!host.HitTestOwnWindow()) return;
        using var bitmap = new System.Drawing.Bitmap(rect.Right - rect.Left, rect.Bottom - rect.Top);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, bitmap.Size);
        output ??= Path.Combine(AppSettings.DirectoryPath, "taskbar-capture.png");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        bitmap.Save(output, System.Drawing.Imaging.ImageFormat.Png);
    }

    public static void RuntimeReport(TaskbarHost host, AppSettings settings, PowerSnapshot snapshot, string output, object? lifecycle = null)
    {
        Native.GetWindowRect(host.Handle, out var rect);
        var parent = Native.GetParent(host.Handle);
        var screen = Forms.Screen.AllScreens.FirstOrDefault(candidate => candidate.DeviceName == settings.MonitorDevice) ?? Forms.Screen.PrimaryScreen!;
        var state = new {
            TimeUtc = DateTimeOffset.UtcNow, ProcessId = Environment.ProcessId,
            Administrator = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator),
            settings.Corner, settings.Visible, settings.HideOnFullscreen, settings.AutoStart,
            settings.Mode, settings.Layout, settings.Density, settings.CycleEnabled, settings.CycleSeconds,
            settings.Temperature, settings.Line1, settings.Line2,
            WindowVisible = host.Visible, Embedded = parent != IntPtr.Zero && Native.ClassName(parent) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd",
            ParentClass = Native.ClassName(parent), ParentHandle = parent.ToInt64(),
            ChildStyle = (Native.GetWindowLongPtr(host.Handle, -16).ToInt64() & 0x40000000) != 0,
            HitTestOwnWindow = host.HitTestOwnWindow(),
            TransparentBackgroundPassesThrough = host.TransparentBackgroundPassesThrough(),
            host.Generation, host.Tier, host.Reason,
            Frame = new { host.Frame.Title, host.Frame.PrimaryText, host.Frame.SecondaryText, host.Frame.Icon, host.Frame.Signature },
            LastPlacement = host.LastPlacement,
            Rendering = host.RenderState,
            Placement = TaskbarPlacement.State, Lifecycle = lifecycle,
            Messages = new { Native.StatusMessage, Native.ResumeMessage, Native.CaptureHostMessage, Native.ExitMessage },
            Bounds = new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom),
            Monitor = new PixelRect(screen.Bounds.Left, screen.Bounds.Top, screen.Bounds.Right, screen.Bounds.Bottom),
            FullscreenWindow = Native.FullscreenWindowInfo(screen.Bounds),
            PrimaryText = host.Frame.PrimaryText, SecondaryText = host.Frame.SecondaryText,
            SensorCount = snapshot.Sensors?.Length ?? 0,
            HardwareCount = snapshot.Hardware?.Length ?? 0,
            SchemaVersion = snapshot.SchemaVersion,
            Sample = snapshot
        };
        File.WriteAllText(output, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void PlacementReport(string[] args)
    {
        var output = args.SkipWhile(a => a != "--out").Skip(1).FirstOrDefault() ?? "placement.json";
        var sizes = new[] { new PixelSize(220, 38), new PixelSize(140, 24), new PixelSize(72, 22) };
        var screens = Forms.Screen.AllScreens.Select(screen => new {
            screen.DeviceName, screen.Primary,
            Bounds = new PixelRect(screen.Bounds.Left, screen.Bounds.Top, screen.Bounds.Right, screen.Bounds.Bottom),
            WorkArea = new PixelRect(screen.WorkingArea.Left, screen.WorkingArea.Top, screen.WorkingArea.Right, screen.WorkingArea.Bottom),
            Left = TaskbarPlacement.Calculate(screen, Corner.Left, sizes),
            Right = TaskbarPlacement.Calculate(screen, Corner.Right, sizes),
            ForegroundIsFullscreen = Native.IsFullscreen(screen.Bounds),
            FullscreenWindow = Native.FullscreenWindowInfo(screen.Bounds),
        }).ToArray();
        File.WriteAllText(output, JsonSerializer.Serialize(screens, new JsonSerializerOptions { WriteIndented = true }));
    }
}
