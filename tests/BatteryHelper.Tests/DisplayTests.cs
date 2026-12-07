using BatteryHelper.Core;
using Xunit;

namespace BatteryHelper.Tests;

public sealed class DisplayTests
{
    private static readonly DateTimeOffset Now = TestData.Now;

    private static DisplayFrame Compose(AppSettings settings, PowerSnapshot? sample = null,
        MetricSet? metrics = null, DisplayMode? mode = null)
    {
        var snapshot = sample ?? TestData.Snapshot(sensors: TestData.CommonSensors());
        return DisplayComposer.Compose(snapshot, settings, metrics, mode, Now);
    }

    [Fact]
    public void PowerModeKeepsTheExistingTwoLineShape()
    {
        var frame = Compose(new AppSettings(), TestData.Snapshot(sensors: TestData.CommonSensors()));
        Assert.Equal("充电 10.0 W", frame.Line1.Text);
        Assert.Equal("CPU 20.0 W · GPU 8.0 W", frame.Line2.Text);
        Assert.Equal("bolt", frame.Icon);
        Assert.True(frame.TwoLine);
    }

    [Fact]
    public void TemperatureModeShowsCpuAndGpuTemperatures()
    {
        var frame = Compose(new AppSettings { Mode = DisplayMode.Temperature });
        Assert.Equal("CPU 60.0°C", frame.Line1.Text);
        Assert.Equal("GPU 55.0°C", frame.Line2.Text);
        Assert.Equal("thermometer", frame.Icon);
    }

    [Fact]
    public void PowerTemperatureModeShowsTotalInputAndTemperatures()
    {
        var frame = Compose(new AppSettings { Mode = DisplayMode.PowerTemperature },
            TestData.Snapshot(SupplyState.Charging, gpuIntegrated: false, cpu: 20, gpu: 8, battery: 10,
                sensors: TestData.CommonSensors()));
        Assert.Equal("整机 ≈28.0 W", frame.Line1.Text);
        Assert.Equal("CPU 60.0°C · GPU 55.0°C", frame.Line2.Text);
    }

    [Fact]
    public void LoadModeShowsCpuGpuAndMemory()
    {
        var frame = Compose(new AppSettings { Mode = DisplayMode.Load });
        Assert.Equal("CPU 23%", frame.Line1.Text);
        Assert.Equal("GPU 78% · 内存 42%", frame.Line2.Text);
        Assert.Equal("gauge", frame.Icon);
    }

    [Fact]
    public void CustomModeUsesSelectedIdsInOrder()
    {
        var settings = new AppSettings {
            Mode = DisplayMode.Custom,
            Line1 = [MetricIds.TempCpu, MetricIds.PowerCpu],
            Line2 = [MetricIds.FanCpu],
        };
        var frame = Compose(settings);
        Assert.Equal("CPU 60.0°C · CPU 20.0 W", frame.Line1.Text);
        Assert.Equal("CPU 2800 RPM", frame.Line2.Text);
    }

    [Fact]
    public void CustomModeSupportsRawSensorIds()
    {
        var sensor = TestData.CommonSensors().First(item => item.Name == "CPU Package");
        var frame = Compose(new AppSettings {
            Mode = DisplayMode.Custom,
            Line1 = [MetricIds.RawPrefix + sensor.Id],
        });
        Assert.Equal("CPU Package 60.0°C", frame.Line1.Text);
    }

    [Fact]
    public void UnknownMetricShowsPlaceholderInsteadOfHidingTheWindow()
    {
        var frame = Compose(new AppSettings { Mode = DisplayMode.Custom, Line1 = ["missing.metric"] });
        Assert.Equal("missing.metric —", frame.Line1.Text);
        Assert.Contains("不可用", frame.Tooltip);
    }

    [Fact]
    public void OneLineLayoutOmitsSecondLine()
    {
        var frame = Compose(new AppSettings { Layout = DisplayLayout.OneLine });
        Assert.False(frame.TwoLine);
        Assert.Equal("", frame.SecondaryText);
        Assert.Equal(frame.PrimaryText, frame.Text);
    }

    [Fact]
    public void MissingMetricKeepsTheWindowContentExplicit()
    {
        var frame = Compose(new AppSettings { Mode = DisplayMode.Temperature }, TestData.Snapshot());
        Assert.Equal("CPU —", frame.Line1.Text);
        Assert.Contains("没有可用", frame.Tooltip);
    }

    [Fact]
    public void FahrenheitChangesDisplayedTemperatureOnly()
    {
        var frame = Compose(new AppSettings { Mode = DisplayMode.Temperature, Temperature = TemperatureUnit.Fahrenheit });
        Assert.Equal("CPU 140.0°F", frame.Line1.Text);
        Assert.Equal("GPU 131.0°F", frame.Line2.Text);
    }

    [Fact]
    public void TooltipAndAccessibilityContainSourcesAndActions()
    {
        var frame = Compose(new AppSettings { Mode = DisplayMode.Temperature });
        Assert.Contains("CPU", frame.AccessibilityText);
        Assert.Contains("点击打开硬件监控", frame.Tooltip);
        Assert.Contains("LibreHardwareMonitor", frame.Tooltip);
    }

    [Fact]
    public void SignatureChangesWhenValuesChange()
    {
        var first = Compose(new AppSettings());
        var second = Compose(new AppSettings(), TestData.Snapshot(sensors: TestData.CommonSensors(),
            cpu: 25, gpu: 9, battery: 12));
        Assert.NotEqual(first.Signature, second.Signature);
    }
}
