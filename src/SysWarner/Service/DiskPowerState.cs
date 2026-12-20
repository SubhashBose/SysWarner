using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SysWarner.Service;

internal enum DiskPower
{
    /// <summary>Windows reports the disk as powered down (power plan's "Turn off hard disk after").</summary>
    OffByWindows,
    /// <summary>The disk itself answered CHECK POWER MODE with "standby" (e.g. its own spin-down timer).</summary>
    Standby,
    /// <summary>The disk answered "active" or "idle": spinning, safe to read.</summary>
    Awake,
    /// <summary>Windows says it's on, but the disk couldn't be asked (USB bridge, RAID, …): read it.</summary>
    AwakeUnconfirmed,
}

/// <summary>
/// Finds out whether a hard disk is asleep without waking it, so its temperature (a SMART read, which
/// spins the disk up) is only read while it's spinning anyway:
/// <list type="number">
/// <item>Ask Windows (<c>GetDevicePowerState</c>). The disk is opened for queries only, so nothing is sent
/// to it. This catches disks that Windows powered down.</item>
/// <item>If Windows says it's on, ask the disk with the ATA command CHECK POWER MODE (E5h). Per the ATA
/// standard this doesn't spin the disk up; it's what <c>smartctl -n standby</c> and CrystalDiskInfo use.
/// This catches disks that went to standby on their own timer, which Windows doesn't know about.</item>
/// </list>
/// </summary>
internal static class DiskPowerState
{
    public static bool IsAsleep(this DiskPower power) => power is DiskPower.OffByWindows or DiskPower.Standby;

    public static string Describe(this DiskPower power) => power switch
    {
        DiskPower.OffByWindows => "asleep (Windows turned it off), not read",
        DiskPower.Standby => "asleep (the disk is in standby), not read",
        DiskPower.Awake => "awake",
        _ => "awake as far as Windows knows (the disk couldn't be asked directly)",
    };

    public static DiskPower Query(int driveNumber)
    {
        if (driveNumber < 0)
            return DiskPower.AwakeUnconfirmed;
        string path = $@"\\.\PhysicalDrive{driveNumber}";

        // 1. Windows. Access 0 = query only: no I/O reaches the disk.
        using (var handle = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
        {
            if (!handle.IsInvalid && GetDevicePowerState(handle, out bool on) && !on)
                return DiskPower.OffByWindows;
        }

        // 2. The disk itself.
        return CheckPowerMode(path) switch
        {
            null => DiskPower.AwakeUnconfirmed,
            // 00h Standby, 01h Standby_y, 40h NV cache mode with the spindle spun down (older drives).
            0x00 or 0x01 or 0x40 => DiskPower.Standby,
            _ => DiskPower.Awake, // 80h–83h idle, FFh active/idle, 41h NV cache mode spun up
        };
    }

    /// <summary>The disk's power mode byte, or null if the command couldn't be sent or was rejected.</summary>
    private static byte? CheckPowerMode(string path)
    {
        using var handle = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;

        // ATA_PASS_THROUGH_EX, laid out by hand (64-bit layout; SysWarner is built for win-x64 only), so the
        // same pinned buffer is both input and output: the reply lands in CurrentTaskFile.
        //   0 Length, 2 AtaFlags, 4 PathId/TargetId/Lun/reserved, 8 DataTransferLength, 12 TimeOutValue,
        //   16 reserved, 24 DataBufferOffset, 32 PreviousTaskFile[8], 40 CurrentTaskFile[8]
        if (IntPtr.Size != 8)
            return null;
        const int size = 48, currentTaskFile = 40;
        var buffer = new byte[size];
        BitConverter.TryWriteBytes(buffer.AsSpan(0), (ushort)size);
        BitConverter.TryWriteBytes(buffer.AsSpan(2), ATA_FLAGS_DRDY_REQUIRED); // no data phase
        BitConverter.TryWriteBytes(buffer.AsSpan(12), 3u); // timeout in seconds; a disk in standby answers at once
        buffer[currentTaskFile + 5] = 0xA0; // device register (device 0), as CrystalDiskInfo sends it
        buffer[currentTaskFile + 6] = 0xE5; // command: CHECK POWER MODE

        if (!DeviceIoControl(handle, IOCTL_ATA_PASS_THROUGH, buffer, size, buffer, size, out _, IntPtr.Zero))
            return null;
        // On return the task file holds the disk's registers: [6] status, [1] sector count = power mode.
        // A real reply has DRDY (40h) set, and BSY (80h) and ERR (01h) clear. Anything else means the command
        // was rejected, or the driver didn't return the registers. An all-zero reply would otherwise read as
        // "standby", and the disk would never be read.
        byte status = buffer[currentTaskFile + 6];
        if ((status & 0xC1) != 0x40)
            return null;
        return buffer[currentTaskFile + 1];
    }

    // ------------------------------------------------------------------ Win32

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x1;
    private const uint FILE_SHARE_WRITE = 0x2;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_ATA_PASS_THROUGH = 0x0004D02C;
    private const ushort ATA_FLAGS_DRDY_REQUIRED = 0x01;

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetDevicePowerState(SafeFileHandle device, out bool isOn);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint controlCode,
        byte[] inBuffer, int inSize, byte[] outBuffer, int outSize,
        out int bytesReturned, IntPtr overlapped);
}
