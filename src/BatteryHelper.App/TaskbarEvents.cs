using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BatteryHelper.App;

/// <summary>
/// Out-of-context WinEvent subscription on Explorer's taskbar (create / destroy / show /
/// hide / reorder / location). Lets the display react to icon changes and Explorer
/// z-order shuffles within ~150 ms instead of waiting for the 1 s timer and 2 s
/// occupancy poll. Polling stays as the fallback when the hook cannot be installed.
/// Callbacks arrive on the thread that installed the hook (the WPF dispatcher).
/// </summary>
internal sealed class TaskbarEvents : IDisposable
{
    private const uint EventMin = 0x8000;      // EVENT_OBJECT_CREATE
    private const uint EventMax = 0x800B;      // EVENT_OBJECT_LOCATIONCHANGE
    private const uint SkipOwnProcess = 0x2;   // WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS
    private static readonly TimeSpan Coalesce = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan MinSpacing = TimeSpan.FromMilliseconds(400);

    private readonly Action<bool> _changed;
    private readonly WinEventProc _callback;
    private readonly DispatcherTimer _timer;
    private IntPtr _hook, _taskbar;
    private uint _process;
    private bool _pending, _targetChanged, _disposed;
    private long _lastFired, _lastAttempt;

    public bool Active => _hook != IntPtr.Zero;
    public int Events { get; private set; }

    /// <param name="changed">Called on the dispatcher; the argument is true when the taskbar window itself moved or resized.</param>
    public TaskbarEvents(Dispatcher dispatcher, Action<bool> changed)
    {
        _changed = changed;
        _callback = OnEvent;
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = Coalesce };
        _timer.Tick += (_, _) => Flush();
    }

    /// <summary>Follow the given taskbar; re-subscribes when Explorer restarts.</summary>
    public void Track(IntPtr taskbar)
    {
        if (_disposed) return;
        var process = taskbar == IntPtr.Zero ? 0u : GetProcess(taskbar);
        if (process == (uint)Environment.ProcessId) process = 0;
        if (taskbar != _taskbar || process != _process) {
            Unhook();
            _taskbar = taskbar; _process = process;
        }
        if (_hook != IntPtr.Zero || process == 0) return;
        var now = Environment.TickCount64;
        if (_lastAttempt != 0 && now - _lastAttempt < 5000) return;
        _lastAttempt = now;
        _hook = SetWinEventHook(EventMin, EventMax, IntPtr.Zero, _callback, process, 0, SkipOwnProcess);
        Lifecycle.Log(_hook == IntPtr.Zero
            ? "taskbar event hook unavailable; using polling"
            : $"taskbar event hook installed for explorer pid {process}");
    }

    private void OnEvent(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        if (_disposed || hook != _hook || window == IntPtr.Zero || _taskbar == IntPtr.Zero) return;
        if (objectId is -8 or -9) return; // OBJID_CARET / OBJID_CURSOR noise; XAML icon changes use other ids
        var self = window == _taskbar;
        if (!self && !IsChild(_taskbar, window)) return;
        Events++;
        if (self && kind == 0x800B) _targetChanged = true;
        if (_pending) return;
        _pending = true;
        _timer.Stop();
        var wait = MinSpacing - TimeSpan.FromMilliseconds(Environment.TickCount64 - _lastFired);
        _timer.Interval = wait > Coalesce ? wait : Coalesce;
        _timer.Start();
    }

    private void Flush()
    {
        _timer.Stop();
        if (!_pending || _disposed) return;
        _pending = false;
        _lastFired = Environment.TickCount64;
        var target = _targetChanged; _targetChanged = false;
        try { _changed(target); } catch (Exception error) { Lifecycle.Log($"taskbar event handler: {error.GetType().Name}: {error.Message}"); }
    }

    private void Unhook()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero; _lastAttempt = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        Unhook();
        GC.KeepAlive(_callback);
    }

    private static uint GetProcess(IntPtr window) => GetWindowThreadProcessId(window, out var process) == 0 ? 0 : process;

    private delegate void WinEventProc(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
