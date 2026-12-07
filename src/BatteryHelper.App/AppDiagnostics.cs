using BatteryHelper.Core;

namespace BatteryHelper.App;

internal sealed record AppDiagnostics(
    bool ServiceConnected,
    DateTimeOffset LastSampleAt,
    double SampleAgeSeconds,
    int Recoveries,
    string ConnectionState,
    bool OldService,
    int SensorCount,
    int HardwareCount,
    bool Visible,
    string? DisplayReason,
    int Tier,
    bool Retained,
    bool Stale,
    long ParentHandle,
    string ParentClass,
    PixelRect Bounds,
    PixelRect TaskbarRect,
    int Dpi,
    int Generation,
    int PendingQueries,
    int QueryRestarts,
    int Placements,
    double? LastGoodAgeSeconds,
    DateTimeOffset LastHeartbeat,
    string ServiceLogTail,
    string UiLogTail);
