namespace SysWarner;

/// <summary>Which optional sensors the service opens. Derived from the shared settings file.</summary>
/// <param name="Drives">SSD/NVMe drives.</param>
/// <param name="HardDisks">Hard disks (HDD).</param>
internal sealed record SensorOptions(bool Gpu, bool Drives, bool HardDisks)
{
    /// <summary>Everything, for the one-off sensor report.</summary>
    public static readonly SensorOptions All = new(true, true, true);

    public static SensorOptions From(AppSettings s) =>
        new(s.GpuTempEnabled, s.DriveTempEnabled, s.HddTempEnabled);
}
