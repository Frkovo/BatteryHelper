using System.Text.Json;
using System.Text.Json.Nodes;
using BatteryHelper.Core;
using Xunit;

namespace BatteryHelper.Tests;

public sealed class SettingsTests
{
    [Fact]
    public void OldSettingsJsonGetsNewDefaults()
    {
        const string json = """{"Corner":1,"Visible":false,"AutoStart":false}""";
        var settings = (JsonSerializer.Deserialize<AppSettings>(json) ?? new()).Normalize();
        Assert.Equal(Corner.Right, settings.Corner);
        Assert.False(settings.Visible);
        Assert.False(settings.AutoStart);
        Assert.Equal(DisplayMode.Power, settings.Mode);
        Assert.Equal(DisplayLayout.TwoLine, settings.Layout);
        Assert.Empty(settings.Line1);
        Assert.Equal(TemperatureUnit.Celsius, settings.Temperature);
        Assert.Equal(5, settings.CycleSeconds);
        Assert.NotEmpty(settings.CycleModes);
    }

    [Fact]
    public void NormalizeRejectsOutOfRangeAndDuplicateValues()
    {
        var settings = new AppSettings {
            Mode = (DisplayMode)99,
            Layout = (DisplayLayout)99,
            Temperature = (TemperatureUnit)99,
            CycleSeconds = 500,
            CycleModes = [],
            Line1 = ["a", "a", "b", "c", "d"],
            Line2 = ["  ", "x"],
            WindowWidth = 100,
            WindowHeight = 99999,
        }.Normalize();
        Assert.Equal(DisplayMode.Power, settings.Mode);
        Assert.Equal(DisplayLayout.TwoLine, settings.Layout);
        Assert.Equal(TemperatureUnit.Celsius, settings.Temperature);
        Assert.Equal(60, settings.CycleSeconds);
        Assert.Equal([DisplayMode.Power, DisplayMode.Temperature, DisplayMode.PowerTemperature, DisplayMode.Load], settings.CycleModes);
        Assert.Equal(["a", "b", "c"], settings.Line1);
        Assert.Equal(["x"], settings.Line2);
        Assert.Equal(560, settings.WindowWidth);
        Assert.Equal(1600, settings.WindowHeight);
    }

    [Fact]
    public void SettingsRoundTripPreservesDisplaySelection()
    {
        var settings = new AppSettings {
            Mode = DisplayMode.Custom,
            Line1 = [MetricIds.TempCpu, MetricIds.PowerTotal],
            Line2 = [MetricIds.FanCpu],
            Layout = DisplayLayout.OneLine,
            Temperature = TemperatureUnit.Fahrenheit,
            CycleEnabled = true,
            CycleModes = [DisplayMode.Power, DisplayMode.Temperature],
            CycleSeconds = 9,
        };
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!.Normalize();
        Assert.Equal(settings.Mode, restored.Mode);
        Assert.Equal(settings.Line1, restored.Line1);
        Assert.Equal(settings.Line2, restored.Line2);
        Assert.Equal(settings.Layout, restored.Layout);
        Assert.Equal(settings.Temperature, restored.Temperature);
        Assert.Equal(settings.CycleModes, restored.CycleModes);
        Assert.Equal(9, restored.CycleSeconds);
    }
}

public sealed class ProtocolTests
{
    [Fact]
    public void SensorsAndHardwareRoundTrip()
    {
        var snapshot = TestData.Snapshot(sensors: TestData.CommonSensors());
        var json = JsonSerializer.Serialize(snapshot);
        var restored = JsonSerializer.Deserialize<PowerSnapshot>(json)!;
        Assert.Equal(Protocol.SchemaVersion, restored.SchemaVersion);
        Assert.Equal(snapshot.Hardware!.Length, restored.Hardware!.Length);
        Assert.Equal(snapshot.Sensors!.Length, restored.Sensors!.Length);
        Assert.Equal(snapshot.Sensors[0].Id, restored.Sensors[0].Id);
        Assert.Equal(snapshot.Sensors[0].Value, restored.Sensors[0].Value);
        Assert.True(snapshot.GpuIsIntegrated == restored.GpuIsIntegrated);
        Assert.Equal(snapshot.PrimaryGpuHardwareId, restored.PrimaryGpuHardwareId);
    }

    [Fact]
    public void OldSnapshotWithoutNewFieldsIsStillReadable()
    {
        var snapshot = TestData.Snapshot();
        var node = JsonNode.Parse(JsonSerializer.Serialize(snapshot))!.AsObject();
        foreach (var name in new[] { "Sensors", "Hardware", "GpuIsIntegrated", "PrimaryGpuHardwareId", "SchemaVersion" })
            node.Remove(name);
        var restored = JsonSerializer.Deserialize<PowerSnapshot>(node.ToJsonString())!;
        Assert.Null(restored.Sensors);
        Assert.Null(restored.Hardware);
        Assert.Null(restored.GpuIsIntegrated);
        Assert.Equal(1, restored.SchemaVersion);
        Assert.Equal(snapshot.CpuPower, restored.CpuPower);
    }

    [Fact]
    public void EmptySnapshotDeclaresCurrentSchema()
    {
        var empty = PowerSnapshot.Empty("test");
        Assert.Equal(Protocol.SchemaVersion, empty.SchemaVersion);
        Assert.Empty(empty.Sensors!);
        Assert.Empty(empty.Hardware!);
    }

    [Fact]
    public void ProtocolAllowsLargeSensorPayloads()
    {
        Assert.True(Protocol.MaxMessageLength >= 1024 * 1024);
        Assert.True(Protocol.MaxSensors >= 256);
        var sensors = Enumerable.Range(0, 64).Select(index =>
            TestData.Sensor("/intelcpu/0", $"CPU Core #{index}", SensorKind.Temperature, "°C", 40 + index,
                $"/intelcpu/0/temperature/{index}")).ToArray();
        var json = JsonSerializer.Serialize(TestData.Snapshot(sensors: sensors));
        Assert.True(json.Length < Protocol.MaxMessageLength);
    }

    [Fact]
    public void SensorFreshnessUsesSlowCadenceForSlowHardware()
    {
        var slow = TestData.Sensor("/nvme/0", "Temperature", SensorKind.Temperature, "°C", 45,
            at: TestData.Now.AddSeconds(-10));
        var fast = TestData.Sensor("/intelcpu/0", "CPU Package", SensorKind.Temperature, "°C", 60,
            at: TestData.Now.AddSeconds(-10));
        var snapshot = TestData.Snapshot(sensors: [slow, fast]);
        var fresh = snapshot.Fresh(TestData.Now);
        Assert.Equal(ReadingStatus.Available, fresh.Sensors!.Single(sensor => sensor.Id == slow.Id).Status);
        Assert.Equal(ReadingStatus.Stale, fresh.Sensors!.Single(sensor => sensor.Id == fast.Id).Status);
    }
}
