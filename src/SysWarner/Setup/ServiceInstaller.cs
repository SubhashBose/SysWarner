using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32;

namespace SysWarner.Setup;

/// <summary>Installs/removes the service pointing at the exe's current location. Write operations need admin.</summary>
internal static class ServiceInstaller
{
    // ---- Read-only queries (work for normal users) ----

    public static string? GetInstalledExePath()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + AppInfo.ServiceName);
            return AppInfo.ExeFromCommandLine(key?.GetValue("ImagePath") as string);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static ServiceControllerStatus? GetStatus()
    {
        try
        {
            using var sc = new ServiceController(AppInfo.ServiceName);
            return sc.Status;
        }
        catch (InvalidOperationException) // not installed
        {
            return null;
        }
    }

    public static uint? GetProcessId()
    {
        IntPtr scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero)
            return null;
        try
        {
            IntPtr svc = OpenService(scm, AppInfo.ServiceName, SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero)
                return null;
            try
            {
                if (!QueryServiceStatusEx(svc, SC_STATUS_PROCESS_INFO, out var status,
                        (uint)Marshal.SizeOf<SERVICE_STATUS_PROCESS>(), out _))
                    return null;
                return status.dwProcessId == 0 ? null : status.dwProcessId;
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    // ---- Admin operations ----

    public static void Install(string exePath)
    {
        if (GetStatus() is not null)
            Uninstall();

        string binPath = $"\"{exePath}\" {AppInfo.ServiceArg}";
        IntPtr scm = OpenSCManager(null, null, SC_MANAGER_CONNECT | SC_MANAGER_CREATE_SERVICE);
        if (scm == IntPtr.Zero)
            throw new Win32Exception();
        try
        {
            IntPtr svc;
            for (int attempt = 0; ; attempt++)
            {
                svc = CreateService(scm, AppInfo.ServiceName, AppInfo.ServiceDisplayName, SERVICE_ALL_ACCESS,
                    SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START, SERVICE_ERROR_NORMAL, binPath,
                    null, IntPtr.Zero, null, null /* LocalSystem */, null);
                if (svc != IntPtr.Zero)
                    break;

                int error = Marshal.GetLastWin32Error();
                if (error == ERROR_SERVICE_MARKED_FOR_DELETE && attempt < 20)
                {
                    Thread.Sleep(500); // previous instance still being deleted
                    continue;
                }
                if (error == ERROR_SERVICE_MARKED_FOR_DELETE)
                    throw new Win32Exception(error,
                        "The old SysWarner service is still being removed. Close the Services console (services.msc) if it is open, then try again.");
                throw new Win32Exception(error);
            }

            try
            {
                SetDescription(svc);
                SetRestartOnFailure(svc);
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }

        Start();
    }

    public static void Start()
    {
        using var sc = new ServiceController(AppInfo.ServiceName);
        if (sc.Status == ServiceControllerStatus.Running)
            return;
        if (sc.Status != ServiceControllerStatus.StartPending)
            sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
    }

    /// <summary>Stops the service if it is installed and running. Returns true if it was running.</summary>
    public static bool StopIfRunning()
    {
        try
        {
            using var sc = new ServiceController(AppInfo.ServiceName);
            var status = sc.Status; // throws if not installed
            if (status == ServiceControllerStatus.Stopped)
                return false;
            if (status != ServiceControllerStatus.StopPending)
                sc.Stop();
            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
            return true;
        }
        catch (InvalidOperationException) when (GetStatus() is null)
        {
            return false; // not installed
        }
    }

    public static void Uninstall()
    {
        if (GetStatus() is null)
            return;
        StopIfRunning();

        IntPtr scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero)
            throw new Win32Exception();
        try
        {
            IntPtr svc = OpenService(scm, AppInfo.ServiceName, DELETE);
            if (svc == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == ERROR_SERVICE_DOES_NOT_EXIST)
                    return;
                throw new Win32Exception(error);
            }
            try
            {
                if (!DeleteService(svc))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error != ERROR_SERVICE_MARKED_FOR_DELETE)
                        throw new Win32Exception(error);
                }
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }

        // The SCM removes the entry once the last handle closes; give it a moment.
        for (int i = 0; i < 20 && GetStatus() is not null; i++)
            Thread.Sleep(250);
    }

    private static void SetDescription(IntPtr svc)
    {
        var description = new SERVICE_DESCRIPTION { lpDescription = AppInfo.ServiceDescription };
        if (!ChangeServiceConfig2(svc, SERVICE_CONFIG_DESCRIPTION, ref description))
            throw new Win32Exception();
    }

    /// <summary>Restart after 5 s, 15 s, 60 s if the service crashes; reset the counter daily.</summary>
    private static void SetRestartOnFailure(IntPtr svc)
    {
        uint[] delaysMs = [5_000, 15_000, 60_000];
        int size = Marshal.SizeOf<SC_ACTION>();
        IntPtr buffer = Marshal.AllocHGlobal(size * delaysMs.Length);
        try
        {
            for (int i = 0; i < delaysMs.Length; i++)
                Marshal.StructureToPtr(new SC_ACTION { Type = SC_ACTION_RESTART, Delay = delaysMs[i] }, buffer + i * size, false);

            var actions = new SERVICE_FAILURE_ACTIONS
            {
                dwResetPeriod = 24 * 60 * 60,
                cActions = (uint)delaysMs.Length,
                lpsaActions = buffer,
            };
            if (!ChangeServiceConfig2(svc, SERVICE_CONFIG_FAILURE_ACTIONS, ref actions))
                throw new Win32Exception();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // ---- Win32 interop ----

    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SC_MANAGER_CREATE_SERVICE = 0x0002;
    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private const uint SERVICE_ALL_ACCESS = 0xF01FF;
    private const uint DELETE = 0x10000;
    private const uint SERVICE_WIN32_OWN_PROCESS = 0x10;
    private const uint SERVICE_AUTO_START = 2;
    private const uint SERVICE_ERROR_NORMAL = 1;
    private const uint SERVICE_CONFIG_DESCRIPTION = 1;
    private const uint SERVICE_CONFIG_FAILURE_ACTIONS = 2;
    private const uint SC_ACTION_RESTART = 1;
    private const uint SC_STATUS_PROCESS_INFO = 0;
    private const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;
    private const int ERROR_SERVICE_MARKED_FOR_DELETE = 1072;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SERVICE_DESCRIPTION
    {
        public string? lpDescription;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SERVICE_FAILURE_ACTIONS
    {
        public uint dwResetPeriod;
        public string? lpRebootMsg;
        public string? lpCommand;
        public uint cActions;
        public IntPtr lpsaActions;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SC_ACTION
    {
        public uint Type;
        public uint Delay;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS_PROCESS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
        public uint dwProcessId;
        public uint dwServiceFlags;
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenService(IntPtr scManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "CreateServiceW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateService(IntPtr scManager, string serviceName, string displayName,
        uint desiredAccess, uint serviceType, uint startType, uint errorControl, string binaryPathName,
        string? loadOrderGroup, IntPtr tagId, string? dependencies, string? serviceStartName, string? password);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteService(IntPtr service);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2(IntPtr service, uint infoLevel, ref SERVICE_DESCRIPTION info);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2(IntPtr service, uint infoLevel, ref SERVICE_FAILURE_ACTIONS info);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusEx(IntPtr service, uint infoLevel,
        out SERVICE_STATUS_PROCESS buffer, uint bufferSize, out uint bytesNeeded);
}
