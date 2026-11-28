using System.Text;
using LibreHardwareMonitor.Hardware;

namespace SysWarner.Service;

/// <summary>Wraps LibreHardwareMonitor. Needs admin/SYSTEM rights and the PawnIO driver for CPU temps.</summary>
internal sealed class SensorReader : IDisposable
{
    // Best "whole CPU" sensor first: Intel package, AMD Tctl/Tdie, then hottest core.
    private static readonly string[] PreferredCpuSensors =
    [
        "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "CCDs Max (Tdie)", "Core Max",
    ];

    // Drive temperatures change slowly; reading them less often also lets SSDs idle.
    private static readonly TimeSpan DriveInterval = TimeSpan.FromSeconds(10);

    private readonly Computer _computer;
    private readonly SensorOptions _options;
    private DateTime _drivesReadUtc = DateTime.MinValue;

    public SensorReader(SensorOptions options)
    {
        _options = options;
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsMemoryEnabled = true,
            IsGpuEnabled = options.Gpu,
            IsStorageEnabled = options.Drives || options.HardDisks,
        };
        _computer.Open();
    }

    public SensorSnapshot Read()
    {
        string? cpuName = null, cpuSensor = null, gpuName = null, driveName = null, hddName = null;
        float? cpuTemp = null, ramTemp = null, gpuTemp = null, driveTemp = null, hddTemp = null;

        var now = DateTime.UtcNow;
        bool refreshDrives = now - _drivesReadUtc >= DriveInterval;
        if (refreshDrives)
            _drivesReadUtc = now;

        foreach (var hardware in _computer.Hardware)
        {
            if (hardware.HardwareType == HardwareType.Storage)
            {
                // LibreHardwareMonitor 0.9.6 doesn't check whether a hard disk is asleep, and reading it
                // would spin it up. So hard disks are a separate, opt-in choice.
                bool hdd = IsHardDisk(hardware);
                if (!(hdd ? _options.HardDisks : _options.Drives))
                    continue;
                if (refreshDrives)
                    UpdateRecursive(hardware); // otherwise keep the last reading
                var value = HottestDriveTemperature(hardware);
                if (hdd && value > (hddTemp ?? float.MinValue))
                {
                    hddTemp = value;
                    hddName = hardware.Name;
                }
                else if (!hdd && value > (driveTemp ?? float.MinValue))
                {
                    driveTemp = value;
                    driveName = hardware.Name;
                }
                continue;
            }

            UpdateRecursive(hardware);
            switch (hardware.HardwareType)
            {
                case HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel:
                    var gpu = PickGpuTemperature(hardware);
                    if (gpu > (gpuTemp ?? float.MinValue)) // hottest GPU, e.g. integrated + dedicated
                    {
                        gpuTemp = gpu;
                        gpuName = hardware.Name;
                    }
                    break;

                case HardwareType.Cpu:
                    cpuName ??= hardware.Name;
                    var (value, sensor) = PickCpuTemperature(hardware);
                    if (value > (cpuTemp ?? float.MinValue)) // hottest CPU on multi-socket boards
                    {
                        cpuTemp = value;
                        cpuSensor = sensor;
                    }
                    break;

                case HardwareType.Memory: // DIMM temperature sensors, on boards/modules that expose them
                    foreach (var s in TemperatureSensors(hardware))
                        if (s.Value > (ramTemp ?? float.MinValue))
                            ramTemp = s.Value;
                    break;
            }
        }

        string? note = null;
        if (cpuTemp is null)
            note = PawnIoInfo.GetInstalledVersion() is null
                ? "PawnIO driver is not installed"
                : "no CPU temperature sensor found";

        return new SensorSnapshot(DateTime.UtcNow, cpuName, cpuTemp, cpuSensor, ramTemp, note,
            gpuName, gpuTemp, driveName, driveTemp, hddName, hddTemp);
    }

    /// <summary>Human-readable dump of every sensor, for troubleshooting.</summary>
    public string BuildReport()
    {
        var snapshot = Read();
        var sb = new StringBuilder();
        var pawn = PawnIoInfo.GetInstalledVersion();
        sb.AppendLine($"PawnIO driver:            {(pawn is null ? "NOT installed" : pawn.ToString())}");
        sb.AppendLine($"Selected CPU temperature: {Format(snapshot.CpuTempC)}  ({snapshot.CpuSensor ?? snapshot.Note})");
        sb.AppendLine($"Selected RAM temperature: {Format(snapshot.RamTempC)}");
        sb.AppendLine($"Selected GPU temperature: {Format(snapshot.GpuTempC)}  ({snapshot.GpuName ?? "no GPU sensor"})");
        sb.AppendLine($"Hottest SSD/NVMe:         {Format(snapshot.DriveTempC)}  ({snapshot.DriveName ?? "no sensor"})");
        sb.AppendLine($"Hottest hard disk (HDD):  {Format(snapshot.HddTempC)}  ({snapshot.HddName ?? "no sensor"})");
        sb.AppendLine();
        foreach (var hardware in _computer.Hardware)
            AppendHardware(sb, hardware, 0);
        return sb.ToString();
    }

    public void Dispose() => _computer.Close();

    private static (float? Value, string? Name) PickCpuTemperature(IHardware cpu)
    {
        var sensors = TemperatureSensors(cpu)
            .Where(s => !s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase)) // "Distance to TjMax"
            .ToList();

        foreach (var name in PreferredCpuSensors)
        {
            var match = sensors.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return (match.Value, match.Name);
        }

        var hottest = sensors.MaxBy(s => s.Value);
        return (hottest?.Value, hottest?.Name);
    }

    /// <summary>"GPU Core" if present; otherwise the hottest GPU sensor.</summary>
    private static float? PickGpuTemperature(IHardware gpu)
    {
        var sensors = TemperatureSensors(gpu).ToList();
        var core = sensors.FirstOrDefault(s => s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase));
        return core?.Value ?? sensors.MaxBy(s => s.Value)?.Value;
    }

    /// <summary>Hottest real reading; "Warning/Critical Temperature" are the drive's limits, not readings.</summary>
    private static float? HottestDriveTemperature(IHardware drive) =>
        TemperatureSensors(drive)
            .Where(s => !s.Name.Contains("Warning", StringComparison.OrdinalIgnoreCase)
                        && !s.Name.Contains("Critical", StringComparison.OrdinalIgnoreCase))
            .Max(s => s.Value);

    /// <summary>LibreHardwareMonitor 0.9.6 identifies drives as /nvme/N, /ssd/N or /hdd/N.</summary>
    private static bool IsHardDisk(IHardware drive) =>
        drive.Identifier.ToString().StartsWith("/hdd/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Temperature sensors with a plausible reading (a missing driver can yield 0 °C).</summary>
    private static IEnumerable<ISensor> TemperatureSensors(IHardware hardware)
    {
        foreach (var s in hardware.Sensors)
            if (s.SensorType == SensorType.Temperature && s.Value is > 0f and < 150f)
                yield return s;
        foreach (var sub in hardware.SubHardware)
            foreach (var s in TemperatureSensors(sub))
                yield return s;
    }

    private static void UpdateRecursive(IHardware hardware)
    {
        hardware.Update();
        foreach (var sub in hardware.SubHardware)
            UpdateRecursive(sub);
    }

    private static void AppendHardware(StringBuilder sb, IHardware hardware, int depth)
    {
        string indent = new(' ', depth * 2);
        sb.AppendLine($"{indent}[{hardware.HardwareType}] {hardware.Name}  {hardware.Identifier}");
        foreach (var s in hardware.Sensors)
            sb.AppendLine($"{indent}  {s.SensorType,-12} {s.Name,-36} {s.Value?.ToString("0.0") ?? "-"}");
        foreach (var sub in hardware.SubHardware)
            AppendHardware(sb, sub, depth + 1);
    }

    private static string Format(float? celsius) => celsius is { } c ? $"{c:0.0} °C" : "n/a";
}
