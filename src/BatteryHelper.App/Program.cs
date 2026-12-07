using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BatteryHelper.Core;
using BatteryHelper.Sensors;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace BatteryHelper.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--occupancy-worker")) { OccupancyWorker.Run(); return; }
        if (args.Contains("--supervise")) { Environment.ExitCode = Lifecycle.Supervise(args); return; }
        if (args.Contains("--render-preview")) { Preview.Render(args); return; }
        if (args.Contains("--inspect-placement")) { Diagnostics.PlacementReport(args); return; }
        if (args.Contains("--quit")) {
            Lifecycle.RequestExit(); Native.PostMessage(new IntPtr(0xffff), Native.ExitMessage, IntPtr.Zero, IntPtr.Zero);
            var wait = Stopwatch.StartNew();
            while (Native.ControlWindow() != IntPtr.Zero && wait.Elapsed.TotalSeconds < 5) Thread.Sleep(100);
            Thread.Sleep(1200); return;
        }
        if (args.Contains("--simulate-resume")) { Native.PostMessage(Native.ControlWindow(), Native.ResumeMessage, IntPtr.Zero, IntPtr.Zero); return; }
        if (args.Contains("--status")) { Native.PostMessage(Native.ControlWindow(), Native.StatusMessage, IntPtr.Zero, IntPtr.Zero); return; }
        if (args.Contains("--recreate-host")) { Native.PostMessage(new IntPtr(0xffff), Native.RecreateHostMessage, IntPtr.Zero, IntPtr.Zero); return; }
        if (args.Contains("--capture-host")) { Native.PostMessage(new IntPtr(0xffff), Native.CaptureHostMessage, IntPtr.Zero, IntPtr.Zero); return; }
        if (args.Contains("--set-corner")) {
            var right = args.SkipWhile(a => a != "--set-corner").Skip(1).FirstOrDefault() == "right";
            Native.PostMessage(new IntPtr(0xffff), Native.CornerMessage, new IntPtr(right ? 1 : 0), IntPtr.Zero); return;
        }
        if (args.Contains("--configure-startup")) {
            var enabled = args.SkipWhile(a => a != "--configure-startup").Skip(1).FirstOrDefault() == "on";
            var settings = AppSettings.Load() with { AutoStart = enabled };
            settings.Save(); AutoStart.Set(enabled);
            if (enabled) AutoStart.StartSupervisor();
            return;
        }
        using var instance = new Mutex(true, "Local\\BatteryHelper.App", out var first);
        if (!first) { if (!args.Contains("--background")) Native.PostMessage(new IntPtr(0xffff), Native.ShowDetailsMessage, IntPtr.Zero, IntPtr.Zero); return; }
        try { var application = new PowerApplication(); application.Run(); }
        catch (Exception error) { Lifecycle.Log($"fatal UI failure: {error.GetType().Name}: {error.Message}"); Environment.ExitCode = 1; }
    }
}
internal sealed class PowerApplication : System.Windows.Application
{
    private AppSettings _settings = AppSettings.Load();
    private PowerSnapshot _snapshot = PowerSnapshot.Empty("正在连接采集服务。");
    private MetricSet _metrics;
    private DisplayFrame _frame;
    private TaskbarHost? _host;
    private TaskbarEvents? _events;
    private readonly OverheadLearner _learner = new(LoadOverhead());
    private static string OverheadPath => Path.Combine(AppSettings.DirectoryPath, "power-model.json");
    private long _fullscreenSince;
    private HwndSource? _control;
    private MainWindow? _details;
    private Forms.NotifyIcon? _tray;
    private readonly CancellationTokenSource _stop = new();
    private readonly EventWaitHandle _heartbeat = Lifecycle.OpenHeartbeat();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Task? _connection;
    private string? _diagnosticsPath;
    private CancellationTokenSource? _connectionStop;
    private readonly SemaphoreSlim _settingsGate = new(1, 1);
    private long _lastTick = Environment.TickCount64;
    private long _lastRecovery;
    private int _recoveries;
    private DateTimeOffset? _lastServiceSample;
    private DateTimeOffset _cycleStarted = DateTimeOffset.UtcNow;
    private int _cycleIndex;
    private DisplayMode _cycleMode;
    private (bool Visible, string? Reason)? _lastDisplayState;
    private bool _oldService;

    public PowerApplication()
    {
        _metrics = MetricEvaluator.Evaluate(_snapshot, _settings);
        _frame = DisplayComposer.Compose(_snapshot, _settings, _metrics);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Lifecycle.DiagnosticPath = e.Args.SkipWhile(a => a != "--diagnostics").Skip(1).FirstOrDefault();
        if (e.Args.Contains("--managed")) {
            using var exit = Lifecycle.OpenExit();
            if (exit.WaitOne(0)) { Shutdown(); return; }
        } else Lifecycle.ResetExit();
        Lifecycle.Log("UI started");
        _diagnosticsPath = e.Args.SkipWhile(a => a != "--diagnostics").Skip(1).FirstOrDefault();
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, error) => {
            LogError("dispatcher", error.Exception);
            error.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, error) => LogError("appdomain", error.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, error) => { LogError("task", error.Exception); error.SetObserved(); };
        Theme.Apply(this);
        _metrics = MetricEvaluator.Evaluate(_snapshot, _settings);
        _frame = DisplayComposer.Compose(_snapshot, _settings, _metrics);
        _host = new TaskbarHost(_settings, _frame);
        _host.DetailsRequested += ShowDetails;
        _events = new TaskbarEvents(Dispatcher, _ => { TaskbarPlacement.Refresh(); UpdatePosition(); });
        _control = new HwndSource(new HwndSourceParameters("BatteryHelper.Control") {
            WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000000, Width = 0, Height = 0
        });
        _control.AddHook((IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled) => {
                if ((uint)message == Native.ShowDetailsMessage) { ShowDetails(); handled = true; }
                if ((uint)message == Native.ExitMessage) { Dispatcher.BeginInvoke(Quit); handled = true; }
                if ((uint)message == Native.ResumeMessage) { Recover("simulated resume"); handled = true; }
                if ((uint)message == Native.StatusMessage) { WriteStatus(); handled = true; }
                if ((uint)message == Native.CornerMessage) { SaveSettings(_settings with { Corner = wParam == IntPtr.Zero ? Corner.Left : Corner.Right }); handled = true; }
                if ((uint)message == Native.RecreateHostMessage) { _host.Recreate(); TaskbarPlacement.Refresh(); UpdatePosition(); handled = true; }
                if ((uint)message == Native.CaptureHostMessage) { Diagnostics.CaptureHost(_host, _diagnosticsPath is null ? null : _diagnosticsPath + ".png"); handled = true; }
                if ((uint)message == Native.TaskbarCreatedMessage) {
                    Dispatcher.BeginInvoke(() => Recover("Explorer taskbar recreated", true));
                }
                if (message == 0x218) {
                    if (wParam.ToInt64() is 6 or 7 or 18) Dispatcher.BeginInvoke(() => Recover("power resume"));
                    if (wParam.ToInt64() == 4) Dispatcher.BeginInvoke(Suspend);
                }
                if (message is 0x7e or 0x2e0 or 0x1a) Dispatcher.BeginInvoke(() => { TaskbarPlacement.Refresh(); UpdatePosition(); });
                return IntPtr.Zero;
        });
        CreateTray();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        InitializeStartup(e.Args.Contains("--managed"));
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        _heartbeat.Set();
        UpdatePosition();
        StartConnection();
        if (e.Args.Contains("--details")) ShowDetails();
    }

    private void OnTick()
    {
        var tick = Environment.TickCount64;
        if (tick - _lastTick > 10000) Recover("timer resumed after suspension");
        _lastTick = tick;
        _heartbeat.Set();
        try {
            Theme.Apply(this);
            RefreshFrame();
            UpdatePosition();
            if (_diagnosticsPath is not null && _host is { } host)
                Diagnostics.RuntimeReport(host, _settings, _snapshot, _diagnosticsPath, new { Recoveries = _recoveries, Connection = _connection?.Status.ToString(), OldService = _oldService });
        } catch (Exception error) {
            LogError("timer", error);
        }
    }

    private void RefreshFrame()
    {
        var now = DateTimeOffset.UtcNow;
        _metrics = MetricEvaluator.Evaluate(_snapshot, _settings, now);
        var mode = _settings.Mode;
        if (_settings.CycleEnabled && _settings.CycleModes.Length > 0) {
            var modes = _settings.CycleModes;
            if (!modes.Contains(_cycleMode) || now - _cycleStarted >= TimeSpan.FromSeconds(_settings.CycleSeconds)) {
                _cycleIndex = (_cycleIndex + 1) % modes.Length;
                _cycleMode = modes[_cycleIndex];
                _cycleStarted = now;
            }
            mode = _cycleMode;
        } else {
            _cycleMode = _settings.Mode;
        }
        _frame = DisplayComposer.Compose(_snapshot, _settings, _metrics, mode, now);
        _host?.Update(_frame, _settings);
        UpdateTrayText();
        _details?.Update(_snapshot, _metrics, _settings, _frame, BuildDiagnostics());
    }


    private async void InitializeStartup(bool managed)
    {
        if (managed) return; // The scheduler already owns this launch; preserve its active definition.
        if (Lifecycle.IsDevelopmentHost) { Lifecycle.Log("startup configuration skipped for dotnet development host"); return; }
        try {
            await Task.Run(() => AutoStart.Set(_settings.AutoStart));
            if (_settings.AutoStart && !_stop.IsCancellationRequested) await Task.Run(AutoStart.StartSupervisor);
        } catch (Exception error) { Lifecycle.Log($"startup configuration failure: {error.GetType().Name}: {error.Message}"); }
    }
    private void Quit() { Lifecycle.RequestExit(); Shutdown(); }
    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (_stop.IsCancellationRequested) return;
        if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(() => Recover("system resume"));
        else if (e.Mode == PowerModes.Suspend) Dispatcher.BeginInvoke(Suspend);
    }
    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (!_stop.IsCancellationRequested && e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
            Dispatcher.BeginInvoke(() => Recover("session available"));
    }
    private void Suspend()
    {
        _connectionStop?.Cancel();
        SetSnapshot(PowerSnapshot.Empty("正在等待系统恢复。"));
        Lifecycle.Log("system suspended");
    }
    private void Recover(string reason, bool recreateTray = false)
    {
        var now = Environment.TickCount64;
        if (_stop.IsCancellationRequested || now - _lastRecovery < 1500) return;
        _lastRecovery = now; _lastTick = now; _recoveries++;
        Lifecycle.Log($"recovery {_recoveries}: {reason}");
        // Keep the last frame and a healthy child window. Only a missing or
        // re-parented window is recreated, so resume/unlock does not blank the display.
        TaskbarPlacement.Refresh();
        _host?.Revalidate();
        if (_tray is null || recreateTray) CreateTray();
        StartConnection();
        UpdatePosition();
    }
    private void StartConnection()
    {
        var previous = _connectionStop; var previousTask = _connection;
        previous?.Cancel();
        if (previous is not null) {
            if (previousTask is null) previous.Dispose();
            else _ = previousTask.ContinueWith(_ => previous.Dispose());
        }
        _connectionStop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _connection = ReadPower(_connectionStop.Token);
        _ = _connection.ContinueWith(t => {
            LogError("power connection", t.Exception?.GetBaseException());
            if (!_stop.IsCancellationRequested) Dispatcher.BeginInvoke(() => Recover("power connection fault"));
        }, TaskContinuationOptions.OnlyOnFaulted);
    }
    private void CreateTray()
    {
        if (_tray is not null) { _tray.Visible = false; _tray.ContextMenuStrip?.Dispose(); _tray.Icon?.Dispose(); _tray.Dispose(); }
        _tray = new Forms.NotifyIcon { Icon = IconFactory.Create(), Text = "BatteryHelper", Visible = true };
        _tray.MouseClick += (_, mouse) => { if (mouse.Button == Forms.MouseButtons.Left) ShowDetails(); };
        RebuildMenu();
    }
    private void WriteStatus()
    {
        if (_host is null) return;
        Directory.CreateDirectory(AppSettings.DirectoryPath);
        Diagnostics.RuntimeReport(_host, _settings, _snapshot, Path.Combine(AppSettings.DirectoryPath, "status.json"),
            new { Recoveries = _recoveries, Connection = _connection?.Status.ToString(), OldService = _oldService, Frame = _frame });
    }

    private AppDiagnostics BuildDiagnostics()
    {
        var now = DateTimeOffset.UtcNow;
        var host = _host;
        var age = Math.Max(0, (now - _snapshot.SampledAt).TotalSeconds);
        var serviceAge = _lastServiceSample is { } serviceAt ? Math.Max(0, (now - serviceAt).TotalSeconds) : double.PositiveInfinity;
        Native.GetWindowRect(host?.Handle ?? IntPtr.Zero, out var rect);
        var parent = host is null ? IntPtr.Zero : Native.GetParent(host.Handle);
        return new AppDiagnostics(
            ServiceConnected: serviceAge < 6,
            LastSampleAt: _snapshot.SampledAt,
            SampleAgeSeconds: age,
            Recoveries: _recoveries,
            ConnectionState: serviceAge < 6 ? "已连接" : _connection is { IsFaulted: true } ? "连接故障" : "等待采集",
            OldService: _oldService,
            SensorCount: _snapshot.Sensors?.Length ?? 0,
            HardwareCount: _snapshot.Hardware?.Length ?? 0,
            Visible: host?.Visible == true,
            DisplayReason: host?.Reason,
            Tier: host?.Tier ?? 0,
            Retained: host?.LastPlacement.Retained == true,
            Stale: host?.LastPlacement.Stale == true,
            ParentHandle: host?.ParentHandle ?? 0,
            ParentClass: host is null ? "" : Native.ClassName(parent),
            Bounds: new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom),
            TaskbarRect: host?.LastPlacement.TaskbarRect ?? default,
            Dpi: host?.LastPlacement.Dpi ?? 0,
            Generation: host?.Generation ?? 0,
            PendingQueries: TaskbarPlacement.PendingQueries,
            QueryRestarts: TaskbarPlacement.QueryRestarts,
            Placements: TaskbarPlacement.Placements,
            LastGoodAgeSeconds: TaskbarPlacement.LastGoodAgeSeconds,
            LastHeartbeat: now,
            ServiceLogTail: "",
            UiLogTail: "");
    }

    private async Task ReadPower(CancellationToken token)
    {
        using var battery = new WindowsBatteryProvider();
        while (!token.IsCancellationRequested) {
            try {
                using var pipe = new NamedPipeClientStream(".", Protocol.PipeName, PipeDirection.In, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(1200, token).ConfigureAwait(false);
                using var reader = new StreamReader(pipe);
                while (pipe.IsConnected && !token.IsCancellationRequested) {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(6));
                    string? line;
                    try { line = await reader.ReadLineAsync(deadline.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("Power pipe has stopped delivering samples."); }
                    if (line is null) break;
                    if (line.Length > Protocol.MaxMessageLength) throw new IOException("Invalid power message length.");
                    if (JsonSerializer.Deserialize<PowerSnapshot>(line) is { } sample)
                        await Dispatcher.InvokeAsync(() => { if (!token.IsCancellationRequested) SetSnapshot(sample, fromService: true); });
                }
            } catch (OperationCanceledException) { break; }
            catch (Exception error) {
                Lifecycle.Log($"power pipe fault: {error.GetType().Name}: {error.Message}");
            }
            if (token.IsCancellationRequested) break;
            var now = DateTimeOffset.UtcNow;
            var fallback = battery.Read(now);
            var unavailable = PowerSnapshot.Empty("采集服务未连接。安装采集组件后可读取 CPU／GPU。");
            var local = unavailable with { Battery = fallback.Presence, Supply = fallback.Supply,
                ExternalPower = fallback.ExternalPower, BatteryPercent = fallback.Percent,
                BatteryPower = fallback.Power, StateReason = fallback.Reason };
            await Dispatcher.InvokeAsync(() => { if (!token.IsCancellationRequested) SetSnapshot(local); });
            try { await Task.Delay(1000, token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
        }
    }

    private void SetSnapshot(PowerSnapshot snapshot, bool fromService = false)
    {
        if (fromService) _lastServiceSample = snapshot.SampledAt;
        _oldService = snapshot.SchemaVersion < Protocol.SchemaVersion && snapshot.Sensors is null;
        var now = DateTimeOffset.UtcNow;
        var fresh = snapshot.Fresh(now);
        // On battery the discharge rate measures the whole machine; learn what the
        // sensors miss (screen, memory, storage, regulators) to correct plugged-in estimates.
        if (fromService && _learner.Observe(fresh, now)) SaveOverhead();
        _snapshot = fresh with { Overhead = _learner.Model };
        RefreshFrame();
        UpdatePosition();
    }

    private static OverheadState? LoadOverhead()
    {
        try {
            return File.Exists(OverheadPath) ? JsonSerializer.Deserialize<OverheadState>(File.ReadAllText(OverheadPath)) : null;
        } catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) {
            Lifecycle.Log($"power model ignored: {error.GetType().Name}: {error.Message}");
            return null;
        }
    }

    private void SaveOverhead()
    {
        try {
            Directory.CreateDirectory(AppSettings.DirectoryPath);
            var temporary = OverheadPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_learner.State));
            File.Move(temporary, OverheadPath, true);
            var model = _learner.Model;
            if (model.Windows is 1 or PlatformOverhead.CalibratedWindows || model.Windows % 30 == 0)
                Lifecycle.Log($"power model: {model.Intercept:F2} W + {model.Slope:P0} × processor ({model.Windows} windows)");
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            Lifecycle.Log($"power model save failed: {error.GetType().Name}: {error.Message}");
        }
    }

    private void UpdateTrayText()
    {
        if (_tray is null) return;
        var text = $"BatteryHelper · {_frame.PrimaryText}\n{_frame.SecondaryText}".Trim();
        _tray.Text = text.Length <= 63 ? text : text[..63];
    }

    private void LogError(string context, Exception? error)
    {
        try {
            Directory.CreateDirectory(AppSettings.DirectoryPath);
            File.AppendAllText(Path.Combine(AppSettings.DirectoryPath, "errors.log"), $"{DateTimeOffset.Now:O} {context} {error}\n");
        } catch { }
        Lifecycle.Log($"{context}: {error?.GetType().Name}: {error?.Message}");
    }

    private void ShowDetails()
    {
        if (_details is null) {
            _details = new MainWindow(_settings, SaveSettings);
            _details.ReconnectRequested += () => { StartConnection(); RefreshFrame(); };
            _details.RemountRequested += () => { TaskbarPlacement.Refresh(); _host?.Revalidate(); UpdatePosition(); };
            _details.Closed += (_, _) => _details = null;
        }
        _details.Update(_snapshot, _metrics, _settings, _frame, BuildDiagnostics());
        _details.Show();
        if (_details.WindowState == WindowState.Minimized) _details.WindowState = WindowState.Normal;
        _details.Activate();
    }

    private async void SaveSettings(AppSettings settings)
    {
        await _settingsGate.WaitAsync();
        try {
            settings = settings.Normalize();
            if (!Lifecycle.IsDevelopmentHost && settings.AutoStart != _settings.AutoStart) await Task.Run(() => AutoStart.Set(settings.AutoStart));
            settings.Save(); _settings = settings;
            _cycleStarted = DateTimeOffset.UtcNow; _cycleIndex = 0; _cycleMode = settings.Mode;
            _details?.SetSettings(settings); RebuildMenu(); RefreshFrame(); UpdatePosition();
            if (!Lifecycle.IsDevelopmentHost && settings.AutoStart) await Task.Run(AutoStart.StartSupervisor);
        } catch (Exception error) {
            LogError("settings save", error);
            System.Windows.MessageBox.Show($"设置未能保存：{error.Message}", "BatteryHelper", MessageBoxButton.OK, MessageBoxImage.Information);
            _details?.SetSettings(_settings);
        } finally { _settingsGate.Release(); }
    }

    private void RebuildMenu()
    {
        if (_tray is null) return;
        var old = _tray.ContextMenuStrip;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开硬件监控", null, (_, _) => ShowDetails());
        var modes = new Forms.ToolStripMenuItem("显示模式");
        foreach (var (mode, label) in new[] {
            (DisplayMode.Power, "功率"), (DisplayMode.Temperature, "温度"), (DisplayMode.PowerTemperature, "功率 + 温度"),
            (DisplayMode.Load, "负载"), (DisplayMode.Custom, "自定义") }) {
            modes.DropDownItems.Add(new Forms.ToolStripMenuItem(label, null,
                (_, _) => SaveSettings(_settings with { Mode = mode, CycleEnabled = false })) {
                Checked = !_settings.CycleEnabled && _settings.Mode == mode,
            });
        }
        modes.DropDownItems.Add(new Forms.ToolStripSeparator());
        modes.DropDownItems.Add(new Forms.ToolStripMenuItem("轮播", null,
            (_, _) => SaveSettings(_settings with { CycleEnabled = !_settings.CycleEnabled })) { Checked = _settings.CycleEnabled });
        menu.Items.Add(modes);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("左下角", null, (_, _) => SaveSettings(_settings with { Corner = Corner.Left })) { Checked = _settings.Corner == Corner.Left });
        menu.Items.Add(new Forms.ToolStripMenuItem("右下角", null, (_, _) => SaveSettings(_settings with { Corner = Corner.Right })) { Checked = _settings.Corner == Corner.Right });
        menu.Items.Add(new Forms.ToolStripMenuItem(_settings.Visible ? "隐藏任务栏功率" : "显示任务栏功率", null, (_, _) => SaveSettings(_settings with { Visible = !_settings.Visible })));
        menu.Items.Add(new Forms.ToolStripMenuItem("登录时自动启动", null, (_, _) => SaveSettings(_settings with { AutoStart = !_settings.AutoStart })) { Checked = _settings.AutoStart });
        menu.Items.Add(new Forms.ToolStripMenuItem("重新挂载显示", null, (_, _) => { TaskbarPlacement.Refresh(); _host?.Revalidate(); UpdatePosition(); }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => Quit());
        _tray.ContextMenuStrip = menu; old?.Dispose();
    }

    private void UpdatePosition()
    {
        if (_host is null) return;
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == _settings.MonitorDevice) ?? Forms.Screen.PrimaryScreen!;
        IReadOnlyList<PixelSize> sizes;
        try { sizes = TaskbarRenderer.Measure(_frame, _settings); }
        catch (Exception error) {
            LogError("display measure", error);
            sizes = [new PixelSize(220, 38)];
        }
        sizes = HoldWidths(sizes);
        var result = TaskbarPlacement.Calculate(screen, _settings.Corner, sizes);
        _events?.Track(new IntPtr(result.ParentHandle));
        TaskbarPlacement.EventDriven = _events?.Active == true;
        // Hide for full-screen apps only after the state has held for a second, so a
        // momentary foreground change (Start, Alt+Tab, a game's splash) never blinks the display.
        var candidate = _settings.HideOnFullscreen ? Native.FullscreenCandidate(screen.Bounds) : null;
        var tick = Environment.TickCount64;
        if (candidate is null) _fullscreenSince = 0;
        else if (_fullscreenSince == 0) _fullscreenSince = tick;
        var fullscreen = candidate is not null && tick - _fullscreenSince >= 1000;
        var hide = !_settings.Visible || result.TaskbarHidden || fullscreen;
        _host.Place(result, hide);
        var visible = _host.Visible;
        var reason = visible ? null
            : !_settings.Visible ? "已关闭"
            : result.TaskbarHidden ? "任务栏隐藏"
            : fullscreen ? $"全屏应用 {candidate!.Value.Process}（{candidate.Value.Class}）"
            : result.Reason;
        if (_lastDisplayState != (visible, reason)) {
            _lastDisplayState = (visible, reason);
            Lifecycle.Log($"display {(visible ? "visible" : "hidden")}: tier={result.Tier} retained={result.Retained} stale={result.Stale} rect={result.Rect.Left},{result.Rect.Top},{result.Rect.Width}x{result.Rect.Height} taskbar={result.TaskbarRect.Width}x{result.TaskbarRect.Height} reason={reason ?? "ok"}");
        }
    }

    private PixelSize[] _heldSizes = [];
    private long _heldSince;
    // Numbers change width every second (9.8 W → 12.4 W). Grow at once so text is
    // never clipped, but shrink only after the narrower size has held for 30 s, so the
    // slot is not resized inside Explorer's window tree on every sample.
    private IReadOnlyList<PixelSize> HoldWidths(IReadOnlyList<PixelSize> sizes)
    {
        var tick = Environment.TickCount64;
        var compatible = _heldSizes.Length == sizes.Count &&
            _heldSizes.Zip(sizes).All(pair => pair.First.Height == pair.Second.Height);
        if (!compatible) { _heldSizes = sizes.ToArray(); _heldSince = tick; return sizes; }
        var grew = sizes.Zip(_heldSizes).Any(pair => pair.First.Width > pair.Second.Width);
        var shrink = tick - _heldSince > 30000;
        if (grew || shrink) {
            _heldSizes = sizes.Zip(_heldSizes).Select(pair =>
                pair.First with { Width = shrink ? pair.First.Width : Math.Max(pair.First.Width, pair.Second.Width) }).ToArray();
            _heldSince = tick;
        }
        return _heldSizes;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged; SystemEvents.SessionSwitch -= OnSessionSwitch;
        _stop.Cancel(); _connectionStop?.Cancel(); _timer.Stop(); _events?.Dispose(); TaskbarPlacement.Stop();
        if (_tray is not null) { _tray.Visible = false; _tray.Icon?.Dispose(); _tray.ContextMenuStrip?.Dispose(); _tray.Dispose(); }
        _details?.Close(); _host?.Dispose(); _control?.Dispose(); _heartbeat.Dispose(); _stop.Dispose();
        Lifecycle.Log("UI exited"); base.OnExit(e);
    }
}
