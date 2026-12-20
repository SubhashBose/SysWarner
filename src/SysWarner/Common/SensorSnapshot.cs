namespace SysWarner;

/// <summary>What the service sends to tray apps, one JSON line per second.</summary>
internal sealed record SensorSnapshot(
    DateTime TimestampUtc,
    string? CpuName,
    float? CpuTempC,
    string? CpuSensor,
    float? RamTempC,
    string? Note,
    string? GpuName = null,
    float? GpuTempC = null,
    string? DriveName = null, // the hottest SSD/NVMe drive
    float? DriveTempC = null,
    string? HddName = null, // the hottest hard disk
    float? HddTempC = null,
    bool HddAsleep = false) // every monitored hard disk is asleep, so none was read (HddTempC is null)
{
    public static SensorSnapshot Failed(string note) => new(DateTime.UtcNow, null, null, null, null, note);
}
