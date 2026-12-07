namespace BatteryHelper.Core;

/// <summary>
/// Power drawn by everything the sensors do not cover (screen, memory, storage, Wi-Fi,
/// fans, VRM and conversion losses), modelled as <c>Intercept + Slope × measured</c>,
/// where "measured" is processor package + discrete GPU.
/// </summary>
public sealed record PlatformOverhead(double Intercept, double Slope, int Windows, DateTimeOffset? CalibratedAt)
{
    /// <summary>Typical laptop before calibration: ~5 W screen/memory/storage floor, ~12 % regulator loss.</summary>
    public static PlatformOverhead Default { get; } = new(5.0, 0.12, 0, null);
    public static PlatformOverhead None { get; } = new(0, 0, 0, null);
    public const int CalibratedWindows = 5;

    public bool Calibrated => Windows >= CalibratedWindows;
    public double Estimate(double measured) => Math.Max(0, Intercept + Slope * Math.Max(0, measured));

    public string Describe() => Calibrated
        ? $"其他部件按本机放电数据校准（{Windows} 分钟样本）"
        : Windows > 0
            ? $"其他部件正在校准（{Windows}/{CalibratedWindows} 分钟放电样本），暂用默认值修正"
            : "其他部件使用默认值；用电池供电几分钟后会自动按本机校准";
}

/// <summary>Serializable regression state; decays so the fit follows the machine's current habits.</summary>
public sealed record OverheadState(double W, double X, double Y, double XX, double XY, int Windows, DateTimeOffset? CalibratedAt)
{
    public static OverheadState Prior()
    {
        // Two pseudo-observations on the default line keep early fits sane and
        // pull an unidentifiable slope (little load variation) toward the default.
        var state = new OverheadState(0, 0, 0, 0, 0, 0, null);
        foreach (var x in new[] { 6d, 30d }) state = state.Add(x, PlatformOverhead.Default.Estimate(x), 1.5);
        return state;
    }

    public OverheadState Add(double x, double y, double weight = 1) =>
        this with { W = W + weight, X = X + weight * x, Y = Y + weight * y, XX = XX + weight * x * x, XY = XY + weight * x * y };

    public OverheadState Decay(double factor) =>
        this with { W = W * factor, X = X * factor, Y = Y * factor, XX = XX * factor, XY = XY * factor };

    public PlatformOverhead Fit()
    {
        if (W <= 0) return PlatformOverhead.Default;
        var meanX = X / W; var meanY = Y / W;
        var varX = XX / W - meanX * meanX;
        var slope = varX > 1e-6 ? (XY / W - meanX * meanY) / varX : PlatformOverhead.Default.Slope;
        slope = Math.Clamp(slope, 0, 0.4);
        var intercept = Math.Clamp(meanY - slope * meanX, 0, 40);
        return new(intercept, slope, Windows, CalibratedAt);
    }
}

/// <summary>
/// Learns <see cref="PlatformOverhead"/> while on battery, where the discharge rate is a
/// real whole-device measurement. Windows' battery rate is smoothed by the embedded
/// controller, so samples are averaged over 60 s windows before fitting.
/// </summary>
public sealed class OverheadLearner
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    private const int MinSamples = 30;
    private const double Forget = 0.995; // per window; half-life ≈ 2.3 h of battery use

    private DateTimeOffset? _start;
    private double _battery, _measured;
    private int _count;

    public OverheadState State { get; private set; }
    public PlatformOverhead Model { get; private set; }

    public OverheadLearner(OverheadState? state = null)
    {
        State = state is { W: > 0 } ? state : OverheadState.Prior();
        Model = State.Fit();
    }

    /// <summary>Feed one fresh sample; returns true when a window was folded into the model.</summary>
    public bool Observe(PowerSnapshot sample, DateTimeOffset now)
    {
        var battery = sample.BatteryPower.Fresh(now);
        var measured = TotalPowerAccounting.Measured(sample, now);
        if (sample.Supply != SupplyState.Discharging || !TotalPowerAccounting.IsUsable(battery) || measured is null) {
            Reset();
            return false;
        }
        if (_start is null || now - _start.Value > Window * 2) { Reset(); _start = now; }
        _battery += battery.Watts!.Value; _measured += measured.Value; _count++;
        if (now - _start!.Value < Window) return false;

        var complete = _count >= MinSamples;
        var x = _measured / Math.Max(1, _count);
        var y = _battery / Math.Max(1, _count) - x;
        Reset();
        // A negative or absurd remainder means the two sources disagree (rate lag on a
        // load step, a stale EC value); such a window teaches nothing.
        if (!complete || y < -1 || y > 60) return false;
        State = State.Decay(Forget).Add(x, Math.Max(0, y)) with {
            Windows = State.Windows + 1,
            CalibratedAt = now,
        };
        Model = State.Fit();
        return true;
    }

    private void Reset() { _start = null; _battery = 0; _measured = 0; _count = 0; }
}
