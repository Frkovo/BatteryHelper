using BatteryHelper.Core;
using Xunit;

namespace BatteryHelper.Tests;

public sealed class MetricTests
{
    private static readonly DateTimeOffset Now = TestData.Now;
    private static readonly AppSettings Settings = new();

    private static MetricSet Evaluate(PowerSnapshot sample, AppSettings? settings = null) =>
        MetricEvaluator.Evaluate(sample, settings ?? Settings, Now);

    private static MetricValue Get(MetricSet set, string id) => set.Get(id) ?? throw new Xunit.Sdk.XunitException($"Missing metric {id}");

    [Fact]
    public void CpuTemperaturePrefersPackageAndFallsBackToCores()
    {
        var set = Evaluate(TestData.Snapshot(sensors: TestData.CommonSensors()));
        Assert.Equal(60, Get(set, MetricIds.TempCpu).Value);
        Assert.Equal(63, Get(set, MetricIds.TempCpuMax).Value);
        Assert.Equal(60.5, Get(set, MetricIds.TempCpuAverage).Value);
        var noPackage = TestData.Snapshot(sensors: TestData.CommonSensors().Where(s => s.Name != "CPU Package").ToArray());
        Assert.Equal(63, Get(Evaluate(noPackage), MetricIds.TempCpu).Value);
    }

    [Fact]
    public void GpuMetricsUsePrimaryDiscreteGpu()
    {
        var set = Evaluate(TestData.Snapshot(sensors: TestData.CommonSensors()));
        Assert.Equal(55, Get(set, MetricIds.TempGpu).Value);
        Assert.Equal(65, Get(set, MetricIds.TempGpuHotspot).Value);
        Assert.Equal(78, Get(set, MetricIds.LoadGpu).Value);
        Assert.Equal(34, Get(set, MetricIds.LoadGpuMemory).Value);
        Assert.Equal(1800, Get(set, MetricIds.ClockGpu).Value);
        Assert.Equal(2 * 1024d * 1024 * 1024, Get(set, MetricIds.GpuMemoryUsed).Value);
    }

    [Fact]
    public void MissingHotspotDoesNotMasqueradeAsCoreTemperature()
    {
        var sensors = TestData.CommonSensors().Where(s => s.Name != "GPU Hot Spot").ToArray();
        Assert.Equal(ReadingStatus.Unavailable, Get(Evaluate(TestData.Snapshot(sensors: sensors)), MetricIds.TempGpuHotspot).Status);
    }

    [Fact]
    public void CpuLoadClockAndVoltageUseExpectedSensors()
    {
        var set = Evaluate(TestData.Snapshot(sensors: TestData.CommonSensors()));
        Assert.Equal(23, Get(set, MetricIds.LoadCpu).Value);
        Assert.Equal(40, Get(set, MetricIds.LoadCpuMax).Value);
        Assert.Equal(4200, Get(set, MetricIds.ClockCpu).Value);
        Assert.Equal(100, Get(set, MetricIds.ClockCpuBus).Value);
        Assert.Equal(1.02, Get(set, MetricIds.VoltageCpu).Value!.Value, 3);
    }

    [Fact]
    public void MemoryMetricsPreferPhysicalMemory()
    {
        var set = Evaluate(TestData.Snapshot(sensors: TestData.CommonSensors()));
        Assert.Equal(42, Get(set, MetricIds.LoadMemory).Value);
        Assert.Equal("12.0 GB", Get(set, MetricIds.MemoryUsed).Text);
        Assert.Equal("18.0 GB", Get(set, MetricIds.MemoryAvailable).Text);
    }

    [Fact]
    public void StorageFanAndNetworkMetricsAggregate()
    {
        var set = Evaluate(TestData.Snapshot(sensors: TestData.CommonSensors()));
        Assert.Equal(55, Get(set, MetricIds.TempStorage).Value);
        Assert.Equal(7, Get(set, MetricIds.LoadStorage).Value);
        Assert.Equal("1.0 MB/s", Get(set, MetricIds.StorageRead).Text);
        Assert.Equal(2800, Get(set, MetricIds.FanCpu).Value);
        Assert.Equal(1800, Get(set, MetricIds.FanSystem).Value);
        Assert.Equal(2800, Get(set, MetricIds.FanMax).Value);
        Assert.Equal("2.0 MB/s", Get(set, MetricIds.NetworkDown).Text);
        Assert.Equal("512.0 KB/s", Get(set, MetricIds.NetworkUp).Text);
        Assert.Equal(42, Get(set, MetricIds.TempMotherboard).Value);
    }

    [Fact]
    public void BatteryMetricsUseSnapshotAndBatterySensors()
    {
        var set = Evaluate(TestData.Snapshot(sensors: TestData.CommonSensors()));
        Assert.Equal(55, Get(set, MetricIds.BatteryPercent).Value);
        Assert.Equal(83.333, Get(set, MetricIds.BatteryHealth).Value!.Value, 2);
        Assert.Equal(31, Get(set, MetricIds.TempBattery).Value);
        Assert.Equal(12.4, Get(set, MetricIds.VoltageBattery).Value!.Value, 2);
        Assert.Equal(ReadingStatus.Unavailable, Get(set, MetricIds.BatteryRuntime).Status);
        var withRuntime = TestData.Snapshot(sensors: TestData.CommonSensors().Append(
            TestData.Sensor("/battery/0", "Remaining Time (Estimated)", SensorKind.TimeSpan, "s", 5400)).ToArray());
        var runtime = Get(Evaluate(withRuntime), MetricIds.BatteryRuntime);
        Assert.Equal(5400, runtime.Value);
        Assert.Equal("1h 30m", runtime.Text);
    }

    [Fact]
    public void PowerMetricsFollowAccountingRules()
    {
        var set = Evaluate(TestData.Snapshot(SupplyState.Charging, gpuIntegrated: false, cpu: 20, gpu: 8, battery: 10));
        Assert.Equal(28, Get(set, MetricIds.PowerTotal).Value);
        Assert.Equal(38, Get(set, MetricIds.PowerInput).Value);
        Assert.Equal(28, Get(set, MetricIds.PowerCpuGpu).Value);
        Assert.Equal(20, Get(set, MetricIds.PowerCpu).Value);
        Assert.Equal(8, Get(set, MetricIds.PowerGpu).Value);
        Assert.Equal(10, Get(set, MetricIds.PowerBattery).Value);
        Assert.Equal(10, Get(set, MetricIds.PowerBatteryCharge).Value);
        Assert.Equal(ReadingStatus.Unavailable, Get(set, MetricIds.PowerBatteryDischarge).Status);
        Assert.Equal("充电", Get(set, MetricIds.PowerSupply).Label);
    }

    [Fact]
    public void DischargingShowsBatteryAsSupplyAndTotal()
    {
        var set = Evaluate(TestData.Snapshot(SupplyState.Discharging, gpuIntegrated: false, battery: 15));
        var supply = Get(set, MetricIds.PowerSupply);
        Assert.Equal("放电", supply.Label);
        Assert.Equal(15, supply.Value);
        Assert.Equal(15, Get(set, MetricIds.PowerTotal).Value);
        Assert.Equal(15, Get(set, MetricIds.PowerBatteryDischarge).Value);
        Assert.Equal(ReadingStatus.Unavailable, Get(set, MetricIds.PowerInput).Status);
    }

    [Fact]
    public void TemperatureUnitOnlyChangesDisplay()
    {
        var fahrenheit = Settings with { Temperature = TemperatureUnit.Fahrenheit };
        var set = Evaluate(TestData.Snapshot(sensors: TestData.CommonSensors()), fahrenheit);
        Assert.Equal("140.0°F", Get(set, MetricIds.TempCpu).Text);
        Assert.Equal(60, Get(set, MetricIds.TempCpu).Value);
    }

    [Fact]
    public void StaleSensorsBecomeUnavailable()
    {
        var sensors = TestData.CommonSensors()
            .Select(s => s with { SampledAt = Now.AddSeconds(-6) })
            .ToArray();
        var set = Evaluate(TestData.Snapshot(sensors: sensors));
        Assert.Equal(ReadingStatus.Stale, Get(set, MetricIds.TempCpu).Status);
        Assert.Null(Get(set, MetricIds.TempCpu).Value);
    }

    [Fact]
    public void SeverityUsesCelsiusThresholds()
    {
        var warning = TestData.CommonSensors();
        warning = warning.Select(s => s.Name == "CPU Package" ? s with { Value = 88 } : s).ToArray();
        Assert.Equal(MetricSeverity.Warning, Get(Evaluate(TestData.Snapshot(sensors: warning)), MetricIds.TempCpu).Severity);
        var critical = TestData.CommonSensors();
        critical = critical.Select(s => s.Name == "CPU Package" ? s with { Value = 96 } : s).ToArray();
        Assert.Equal(MetricSeverity.Critical, Get(Evaluate(TestData.Snapshot(sensors: critical)), MetricIds.TempCpu).Severity);
    }

    [Fact]
    public void RawSensorCanBeEvaluatedAndSelected()
    {
        var sensors = TestData.CommonSensors();
        var sensor = sensors.First(s => s.Name == "CPU Package");
        var set = Evaluate(TestData.Snapshot(sensors: sensors));
        var metric = Get(set, MetricIds.RawPrefix + sensor.Id);
        Assert.Equal("CPU Package", metric.Label);
        Assert.Equal(60, metric.Value);
        Assert.Equal(MetricGroup.Raw, metric.Definition.Group);
        Assert.Null(MetricEvaluator.EvaluateRaw(TestData.Snapshot(sensors: sensors), "missing", Settings, Now));
    }

    [Fact]
    public void StorageTemperatureDoesNotUseWarningOrCriticalThresholds()
    {
        var thresholds = new[] {
            TestData.Sensor("/nvme/0", "Warning Temperature", SensorKind.Temperature, "°C", 70),
            TestData.Sensor("/nvme/0", "Critical Temperature", SensorKind.Temperature, "°C", 75),
        };
        Assert.Equal(ReadingStatus.Unavailable, Get(Evaluate(TestData.Snapshot(sensors: thresholds)), MetricIds.TempStorage).Status);
        var withActual = thresholds.Append(TestData.Sensor("/nvme/0", "Temperature", SensorKind.Temperature, "°C", 48)).ToArray();
        Assert.Equal(48, Get(Evaluate(TestData.Snapshot(sensors: withActual)), MetricIds.TempStorage).Value);
    }

    [Fact]
    public void GpuTemperatureProxyUsesCpuPackageAndSaysSo()
    {
        var proxy = Get(Evaluate(TestData.Snapshot(sensors: TestData.CommonSensors())), MetricIds.TempGpuProxy);
        Assert.Equal(60, proxy.Value);
        Assert.Contains("代理", proxy.Reason);
        Assert.Contains("CPU 封装", proxy.Source);
        Assert.Equal(MetricSeverity.Normal, proxy.Severity);
    }

    [Fact]
    public void PrimaryGpuFallsBackToDiscreteWhenIdIsMissing()
    {
        var sample = TestData.Snapshot(sensors: TestData.CommonSensors()) with { PrimaryGpuHardwareId = null };
        Assert.Equal(55, Get(Evaluate(sample), MetricIds.TempGpu).Value);
    }

    [Fact]
    public void MissingMetricsAreExplicitAndNeverFabricated()
    {
        var set = Evaluate(TestData.Snapshot());
        var temp = Get(set, MetricIds.TempCpu);
        Assert.Equal(ReadingStatus.Unavailable, temp.Status);
        Assert.Null(temp.Value);
        Assert.Contains("没有可用", temp.Reason);
        Assert.Equal("—", temp.Text);
    }

    [Fact]
    public void AllCatalogIdsAreUniqueAndHaveDefinitions()
    {
        var ids = MetricCatalog.All.Select(metric => metric.Id).ToArray();
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.All(ids, id => Assert.NotNull(MetricCatalog.Find(id)));
    }
}
