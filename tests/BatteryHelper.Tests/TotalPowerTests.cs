using BatteryHelper.Core;
using Xunit;

namespace BatteryHelper.Tests;

public sealed class TotalPowerTests
{
    private static readonly DateTimeOffset Now = TestData.Now;

    [Fact]
    public void ConsumptionExcludesChargingButInputIncludesIt()
    {
        var sample = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: false, cpu: 20, gpu: 8, battery: 10);
        Assert.Equal(28, TotalPowerAccounting.Total(sample, Now).Watts);
        var input = TotalPowerAccounting.Input(sample, Now);
        Assert.Equal(38, input.Watts);
        Assert.Contains("估算", input.Coverage);
        Assert.Equal(28, TotalPowerAccounting.CpuPlusGpu(sample, Now).Watts);
    }

    [Fact]
    public void IntegratedGpuIsCountedOnceThroughPackage()
    {
        // CPU (20 W) already has the 8 W graphics domain removed; the package is 28 W.
        var sample = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: true, cpu: 20, gpu: 8, battery: 10);
        Assert.Equal(28, TotalPowerAccounting.Total(sample, Now).Watts);
        Assert.Equal(38, TotalPowerAccounting.Input(sample, Now).Watts);
        Assert.Equal(28, TotalPowerAccounting.CpuPlusGpu(sample, Now).Watts);
    }

    [Fact]
    public void WithoutPackageTheGraphicsDomainIsAddedBackToCpu()
    {
        var sample = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: true, cpu: 20, gpu: 8, battery: 10) with {
            CpuPower = PowerReading.Measured(20, "test cpu", CpuPowerAccounting.Coverage, Now),
            CpuPackagePower = TestData.Missing("no package"),
        };
        Assert.Equal(28, TotalPowerAccounting.Total(sample, Now).Watts);
    }

    [Fact]
    public void PlatformOverheadIsAddedOnExternalPower()
    {
        var sample = TestData.Snapshot(SupplyState.ExternalPowerIdle, gpuIntegrated: true, cpu: 12, gpu: 3, battery: 0) with {
            Overhead = new PlatformOverhead(5, 0.1, 10, Now),
        };
        // package 15 W + (5 + 0.1 × 15) W
        Assert.Equal(21.5, TotalPowerAccounting.Total(sample, Now).Watts!.Value, 6);
        Assert.Contains("校准", TotalPowerAccounting.Total(sample, Now).Reason);
    }

    [Fact]
    public void MissingModelUsesTheDefault()
    {
        var sample = TestData.Snapshot(SupplyState.ExternalPowerIdle, gpuIntegrated: false, cpu: 20, gpu: 0, battery: 0) with { Overhead = null };
        Assert.Equal(20 + PlatformOverhead.Default.Estimate(20), TotalPowerAccounting.Total(sample, Now).Watts!.Value, 6);
    }

    [Fact]
    public void BreakdownSumsToTheEstimate()
    {
        var sample = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: true, cpu: 20, gpu: 8, battery: 10) with {
            CpuPower = PowerReading.Measured(20, "test cpu", CpuPowerAccounting.Coverage, Now),
            Overhead = new PlatformOverhead(4, 0.1, 10, Now),
        };
        var parts = TotalPowerAccounting.Breakdown(sample, Now);
        Assert.Equal(["CPU", "核显", "屏幕、内存及其他"], parts.Select(part => part.Label));
        Assert.Equal(TotalPowerAccounting.Total(sample, Now).Watts!.Value, parts.Sum(part => part.Watts!.Value), 6);
    }

    [Fact]
    public void MeasuredBreakdownShowsTheRemainder()
    {
        var sample = TestData.Snapshot(SupplyState.Discharging, gpuIntegrated: false, cpu: 10, gpu: 5, battery: 24);
        var others = TotalPowerAccounting.Breakdown(sample, Now).Single(part => part.Label == "屏幕、内存及其他");
        Assert.Equal(9, others.Watts);
    }

    [Fact]
    public void UnknownGpuKindIsNotAdded()
    {
        var sample = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: null, cpu: 20, gpu: 8, battery: 10);
        var input = TotalPowerAccounting.Input(sample, Now);
        Assert.Equal(30, input.Watts);
        Assert.Contains("类型未知", input.Reason);
    }

    [Fact]
    public void MeasuredInputWinsOverEstimate()
    {
        var sample = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: false, cpu: 20, gpu: 8, battery: 10, input: 55);
        Assert.Equal(55, TotalPowerAccounting.Input(sample, Now).Watts);
        Assert.Equal(45, TotalPowerAccounting.Total(sample, Now).Watts); // input minus charging
        Assert.False(TotalPowerAccounting.IsEstimate(TotalPowerAccounting.Input(sample, Now)));
    }

    [Fact]
    public void DischargingHasNoAdapterInputAndUsesBatteryForTotal()
    {
        var sample = TestData.Snapshot(SupplyState.Discharging, gpuIntegrated: false, cpu: 20, gpu: 8, battery: 15);
        Assert.Equal(ReadingStatus.Unavailable, TotalPowerAccounting.Input(sample, Now).Status);
        var total = TotalPowerAccounting.Total(sample, Now);
        Assert.Equal(15, total.Watts);
        Assert.Contains("电池放电", total.Coverage);
    }

    [Fact]
    public void DischargingWithoutBatteryRateFallsBackToEstimate()
    {
        var sample = TestData.Snapshot(SupplyState.Discharging, gpuIntegrated: false, cpu: 20, gpu: 8) with {
            BatteryPower = TestData.Missing("no battery rate"),
        };
        var total = TotalPowerAccounting.Total(sample, Now);
        Assert.Equal(28, total.Watts);
        Assert.True(TotalPowerAccounting.IsEstimate(total));
    }

    [Fact]
    public void MissingBatteryChargeRateStillReturnsEstimateWithReason()
    {
        var sample = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: false, cpu: 20, gpu: 8) with {
            BatteryPower = TestData.Missing("no battery rate"),
        };
        var input = TotalPowerAccounting.Input(sample, Now);
        Assert.Equal(28, input.Watts);
        Assert.Contains("偏低", input.Reason);
    }

    [Fact]
    public void MissingProcessorPowerPreventsEstimateButBatteryStillMeasuresDischarge()
    {
        var charging = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: false) with {
            CpuPower = TestData.Missing("no cpu power"),
            CpuPackagePower = TestData.Missing("no package power"),
        };
        Assert.Equal(ReadingStatus.Unavailable, TotalPowerAccounting.Input(charging, Now).Status);
        Assert.Equal(ReadingStatus.Unavailable, TotalPowerAccounting.Total(charging, Now).Status);
        var discharging = TestData.Snapshot(SupplyState.Discharging, gpuIntegrated: false, battery: 15) with {
            CpuPower = TestData.Missing("no cpu power"),
        };
        Assert.Equal(15, TotalPowerAccounting.Total(discharging, Now).Watts);
    }

    [Fact]
    public void ZeroIsAValidEstimate()
    {
        var sample = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: false, cpu: 0, gpu: 0, battery: 0);
        var input = TotalPowerAccounting.Input(sample, Now);
        Assert.Equal(ReadingStatus.Available, input.Status);
        Assert.Equal(0, input.Watts);
    }

    [Fact]
    public void InvalidGpuIsNotSummed()
    {
        var sample = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: false, cpu: 20, gpu: 8, battery: 0) with {
            GpuPower = TestData.Power(8) with { Watts = double.NaN },
        };
        Assert.Equal(20, TotalPowerAccounting.Input(sample, Now).Watts);
    }

    [Fact]
    public void EstimateRejectsStaleComponents()
    {
        var stale = TestData.Snapshot(SupplyState.Charging, gpuIntegrated: false, cpu: 20, gpu: 8, battery: 10) with {
            CpuPower = TestData.Power(20, Now.AddSeconds(-6)),
            CpuPackagePower = TestData.Power(20, Now.AddSeconds(-6)),
        };
        Assert.Equal(ReadingStatus.Unavailable, TotalPowerAccounting.Input(stale, Now).Status);
    }
}

public sealed class OverheadLearnerTests
{
    private static readonly DateTimeOffset Start = TestData.Now;

    // Simulate a minute on battery at a given processor load and true platform overhead.
    private static void Minute(OverheadLearner learner, ref DateTimeOffset time, double package, double overhead)
    {
        for (var second = 0; second <= 60; second++) {
            var sample = TestData.Snapshot(SupplyState.Discharging, gpuIntegrated: true, cpu: package, gpu: 0,
                battery: package + overhead, at: time) with { CpuPackagePower = TestData.Power(package, time) };
            sample = sample with { CpuPackagePower = PowerReading.Measured(package, "test", "test", time) };
            learner.Observe(sample, time);
            time = time.AddSeconds(1);
        }
    }

    [Fact]
    public void LearnsInterceptAndSlopeFromDischarge()
    {
        var learner = new OverheadLearner();
        var time = Start;
        // True overhead: 7 W + 15 % of processor power.
        for (var round = 0; round < 20; round++)
            foreach (var package in new[] { 5d, 12d, 25d, 40d })
                Minute(learner, ref time, package, 7 + 0.15 * package);
        var model = learner.Model;
        Assert.True(model.Calibrated);
        Assert.InRange(model.Estimate(5), 7.4, 8.2);
        Assert.InRange(model.Estimate(40), 12.4, 13.6);
    }

    [Fact]
    public void IgnoresExternalPowerAndInconsistentWindows()
    {
        var learner = new OverheadLearner();
        var time = Start;
        for (var second = 0; second < 200; second++, time = time.AddSeconds(1))
            Assert.False(learner.Observe(TestData.Snapshot(SupplyState.Charging, at: time), time));
        Minute(learner, ref time, 30, -10); // battery below processor power: rate lag, discard
        Assert.Equal(0, learner.Model.Windows);
    }

    [Fact]
    public void StateRoundTripsAndStartsFromTheDefault()
    {
        var fresh = new OverheadLearner();
        Assert.False(fresh.Model.Calibrated);
        Assert.Equal(PlatformOverhead.Default.Estimate(20), fresh.Model.Estimate(20), 3);
        var time = Start;
        for (var round = 0; round < 6; round++) Minute(fresh, ref time, 15, 9);
        var restored = new OverheadLearner(fresh.State);
        Assert.Equal(fresh.Model, restored.Model);
    }
}
