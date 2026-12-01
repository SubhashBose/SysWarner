using System.ServiceProcess;
using SysWarner.Service;
using SysWarner.Setup;
using SysWarner.Tray;

namespace SysWarner;

/// <summary>
/// One executable, three modes:
///   SysWarner.exe                       tray app (default; runs as the logged-in user)
///   SysWarner.exe --service             Windows service (started by the Service Control Manager)
///   SysWarner.exe --elevated &lt;action&gt; [arg]   one-shot admin task, launched by the tray app through UAC
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 1 && args[0] == AppInfo.ServiceArg)
        {
            ServiceBase.Run(new SensorService());
            return 0;
        }

        ApplicationConfiguration.Initialize();

        if (args.Length >= 2 && args[0] == AppInfo.ElevatedArg)
            return ElevatedActions.Run(args[1], args.Length >= 3 ? args[2] : null);

        // One tray instance per logged-in session and folder (autostart entries and the service may all start it).
        using var mutex = new Mutex(initiallyOwned: true, AppInfo.TrayMutexName, out bool createdNew);
        if (!createdNew)
            return 0;

        Application.Run(new TrayApp());
        return 0;
    }
}
