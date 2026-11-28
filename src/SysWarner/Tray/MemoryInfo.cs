using System.Runtime.InteropServices;

namespace SysWarner.Tray;

/// <summary>Physical RAM usage. Needs no admin rights, so it works even without the service.</summary>
internal sealed record MemoryInfo(ulong TotalBytes, ulong AvailableBytes)
{
    private const double GiB = 1024.0 * 1024 * 1024;

    public double UsedPercent => TotalBytes == 0 ? 0 : 100.0 * (TotalBytes - AvailableBytes) / TotalBytes;
    public double TotalGb => TotalBytes / GiB;
    public double UsedGb => (TotalBytes - AvailableBytes) / GiB;

    public static MemoryInfo? Read()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status) ? new MemoryInfo(status.ullTotalPhys, status.ullAvailPhys) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}
